"""Auth and error-mapping tests for the RAG HTTP service. They never load an embedding model or
talk to Qdrant: every request here is answered (or refused) before any heavy work starts.

    pip install -r requirements-dev.txt
    pytest tests/test_service_security.py
"""

import sys
from pathlib import Path

import pytest
from fastapi.testclient import TestClient

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

import config  # noqa: E402
import main  # noqa: E402
from api.ingest import ScannedPdfError, UnreadablePdfError, ingest_document  # noqa: E402

KEY = "test-key-0123456789"


@pytest.fixture()
def client(monkeypatch):
    monkeypatch.setattr(config, "RAG_API_KEY", KEY)
    # No `with` block: that would run the lifespan hook, which loads the embedding model.
    return TestClient(main.app)


# A collection name with a space is rejected with 400 by the route itself, before any model or
# Qdrant work - so "400" proves the request got past authentication, "401" proves it did not.
PASSES_AUTH_PATH = "/api/kb/bad%20name/query"


def test_health_is_open_without_a_key(client):
    # /health talks to Qdrant, so only assert it is not an auth failure.
    assert client.get("/health").status_code != 401


def test_health_names_the_answering_model_but_never_a_key(client, monkeypatch):
    monkeypatch.setattr(main, "qdrant_is_healthy", lambda: True)
    monkeypatch.setattr(config, "LLM_PROVIDER", "openai")
    monkeypatch.setattr(config, "LLM_MODEL", "gpt-test")
    monkeypatch.setattr(config, "OPENAI_API_KEY", "sk-secret-value")
    body = client.get("/health").json()
    assert body["llm_provider"] == "openai"
    assert body["llm_model"] == "gpt-test"
    assert "sk-secret-value" not in str(body)
    assert KEY not in str(body)


@pytest.mark.parametrize("method,path", [
    ("POST", "/api/kb/kb_x/query"),
    ("POST", "/api/kb/kb_x/ingest?document_id=d"),
    ("DELETE", "/api/kb/kb_x"),
    ("DELETE", "/api/kb/kb_x/documents/d1"),
])
def test_every_data_route_refuses_requests_without_the_key(client, method, path):
    r = client.request(method, path, json={"question": "hi"} if method == "POST" else None)
    assert r.status_code == 401
    assert "api key" in r.json()["detail"].lower()


def test_wrong_key_is_refused(client):
    r = client.post(PASSES_AUTH_PATH, json={"question": "hi"}, headers={"X-Rag-Api-Key": KEY + "x"})
    assert r.status_code == 401


def test_key_of_different_length_is_refused_without_error(client):
    r = client.post(PASSES_AUTH_PATH, json={"question": "hi"}, headers={"X-Rag-Api-Key": "x"})
    assert r.status_code == 401


def test_right_key_gets_past_authentication(client):
    r = client.post(PASSES_AUTH_PATH, json={"question": "hi"}, headers={"X-Rag-Api-Key": KEY})
    assert r.status_code == 400  # reached the route and failed its own validation


def test_without_a_configured_key_the_service_stays_open(monkeypatch):
    monkeypatch.setattr(config, "RAG_API_KEY", None)
    r = TestClient(main.app).post(PASSES_AUTH_PATH, json={"question": "hi"})
    assert r.status_code == 400  # not 401: auth is off, which is what the startup warning is about


def test_key_is_not_accepted_in_the_query_string(client):
    r = client.post(PASSES_AUTH_PATH + f"?x_rag_api_key={KEY}", json={"question": "hi"})
    assert r.status_code == 401


# ---------------------------------------------------------------- AI provider failures

def _openai_error(cls_name: str, status: int, message: str):
    openai = pytest.importorskip("openai")
    httpx = pytest.importorskip("httpx")
    response = httpx.Response(status, request=httpx.Request("POST", "https://api.openai.com/v1/chat/completions"))
    return getattr(openai, cls_name)(message, response=response, body=None)


def _ask_with_failure(client, monkeypatch, exc):
    monkeypatch.setattr(main, "_ensure_ready", lambda: None)
    monkeypatch.setitem(main._state, "embeddings", None)
    monkeypatch.setitem(main._state, "llm", None)

    def boom(**_kwargs):
        raise exc

    monkeypatch.setattr(main, "answer_question", boom)
    return client.post("/api/kb/kb_x/query", json={"question": "hi"}, headers={"X-Rag-Api-Key": KEY})


def test_out_of_credits_is_a_clear_503_not_a_bare_500(client, monkeypatch):
    exc = _openai_error("RateLimitError", 429, "Error code: 429 - You have no credits remaining.")
    r = _ask_with_failure(client, monkeypatch, exc)
    assert r.status_code == 503
    assert "OpenAI is out of credits" in r.json()["detail"]


def test_a_wrapped_provider_error_is_still_recognised(client, monkeypatch):
    # langchain re-raises the SDK error; the status lives on the cause.
    inner = _openai_error("RateLimitError", 429, "Rate limit reached, slow down")
    try:
        raise RuntimeError("chain failed") from inner
    except RuntimeError as outer:
        r = _ask_with_failure(client, monkeypatch, outer)
    assert r.status_code == 503
    assert "rate-limiting" in r.json()["detail"]


def test_a_rejected_provider_key_is_never_echoed(client, monkeypatch):
    exc = _openai_error("AuthenticationError", 401, "Incorrect API key provided: sk-proj-abc123SECRETxyz")
    r = _ask_with_failure(client, monkeypatch, exc)
    assert r.status_code == 503
    assert "rejected" in r.json()["detail"]
    assert "SECRET" not in r.text and "sk-proj" not in r.text


def test_an_unknown_failure_names_only_its_type(client, monkeypatch):
    r = _ask_with_failure(client, monkeypatch, ValueError("internal detail sk-secret"))
    assert r.status_code == 503
    assert r.json()["detail"] == "Answering failed (ValueError). See the RAG service log."


# ---------------------------------------------------------------- PDF error classification

def _ingest(path: Path):
    return ingest_document(
        collection_name="kb_test", document_id="d1", pdf_path=path, filename=path.name,
        chunk_size=500, chunk_overlap=50, embeddings=None,
    )


def test_corrupt_pdf_is_reported_as_unreadable_not_scanned(tmp_path):
    bad = tmp_path / "corrupt.pdf"
    bad.write_bytes(b"%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF")
    with pytest.raises(UnreadablePdfError) as exc:
        _ingest(bad)
    assert "could not be read" in str(exc.value) or "no readable pages" in str(exc.value)
    assert "scanned" not in str(exc.value).lower()


def test_garbage_bytes_are_unreadable(tmp_path):
    bad = tmp_path / "garbage.pdf"
    bad.write_bytes(b"this is not a pdf at all " * 40)
    with pytest.raises(UnreadablePdfError):
        _ingest(bad)


def test_image_only_pdf_is_reported_as_scanned(tmp_path):
    pymupdf = pytest.importorskip("pymupdf")
    doc = pymupdf.open()
    doc.new_page()  # a real page with no text layer
    blank = tmp_path / "blank.pdf"
    doc.save(blank)
    with pytest.raises(ScannedPdfError) as exc:
        _ingest(blank)
    assert "scanned" in str(exc.value).lower()


def test_both_pdf_errors_map_to_4xx_so_the_caller_does_not_retry():
    # Callers should retry only 5xx; a deterministic rejection must be a 4xx.
    # main.ingest maps both exception types to 422.
    import inspect
    src = inspect.getsource(main.ingest)
    assert "except (ScannedPdfError, UnreadablePdfError)" in src
    assert "status_code=422" in src
