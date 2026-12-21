"""Per-company stores: the text-document route and a question that searches a company's
collection together with the shared library. No network: Qdrant, the embedder and the
model are replaced with stand-ins.

    pytest tests/test_company_collections.py
"""

import sys
from pathlib import Path

import pytest
from fastapi.testclient import TestClient
from langchain_core.documents import Document

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

import config  # noqa: E402
import main  # noqa: E402
from api import chat  # noqa: E402
from rag import answer_cache  # noqa: E402

KEY = "test-key-0123456789"
HEADERS = {"X-Rag-Api-Key": KEY}


@pytest.fixture()
def client(monkeypatch):
    monkeypatch.setattr(config, "RAG_API_KEY", KEY)
    monkeypatch.setattr(config, "QDRANT_PATH", None)
    return TestClient(main.app)


def test_text_document_route_needs_the_key(client):
    r = client.put("/api/kb/kb_x/documents/doc-1", json={"title": "t", "text": "hello"})
    assert r.status_code == 401


@pytest.mark.parametrize("collection, document_id, body, status", [
    ("bad%20name", "doc-1", {"text": "hello"}, 400),
    ("kb_x__answers", "doc-1", {"text": "hello"}, 400),      # an answer-cache collection
    ("kb_x", "bad%20id", {"text": "hello"}, 400),
    ("kb_x", "doc-1", {"text": "   "}, 400),
])
def test_text_document_route_rejects_bad_input_before_any_work(client, collection, document_id, body, status):
    r = client.put(f"/api/kb/{collection}/documents/{document_id}", json=body, headers=HEADERS)
    assert r.status_code == status


def test_text_document_is_stored_and_shared_library_clears_every_cache(client, monkeypatch):
    calls, cleared = [], []
    monkeypatch.setattr(main, "_ensure_ready", lambda: None)
    monkeypatch.setitem(main._state, "embeddings", object())
    monkeypatch.setattr(main, "ingest_text", lambda **kw: calls.append(kw) or {"pages": 1, "chunks": 3})
    monkeypatch.setattr(answer_cache, "clear_all", lambda: cleared.append(True))

    r = client.put("/api/kb/pdf_rag_abc/documents/doc-1", json={"title": "SOP", "text": "Steps"}, headers=HEADERS)
    assert r.status_code == 200 and r.json() == {"pages": 1, "chunks": 3}
    assert calls[0]["collection_name"] == "pdf_rag_abc" and calls[0]["document_id"] == "doc-1"
    assert cleared == []                                   # a company document clears only its own cache

    r = client.put("/api/kb/pdf_rag/documents/doc-2", json={"title": "SOP", "text": "Steps", "shared": True}, headers=HEADERS)
    assert r.status_code == 200
    assert cleared == [True]


def test_query_rejects_a_bad_extra_collection(client):
    r = client.post("/api/kb/kb_x/query", json={"question": "hi", "extra_collections": ["bad name"]}, headers=HEADERS)
    assert r.status_code == 400


def test_question_searches_the_company_store_and_the_shared_library(monkeypatch):
    stores = {
        "company": [(Document(page_content="company SOP", metadata={"document_id": "c1", "source_file": "Company SOP"}), 0.70)],
        "shared": [(Document(page_content="library SOP", metadata={"document_id": "s1", "source_file": "Library SOP"}), 0.90),
                   (Document(page_content="library extra", metadata={"document_id": "s2", "source_file": "Library extra"}), 0.20)],
        "other_company": [(Document(page_content="secret", metadata={"document_id": "x"}), 0.99)],
    }
    seen_prompt_docs, cache_keys = [], []
    monkeypatch.setattr(chat.index_meta, "check_before_query", lambda name: None)
    monkeypatch.setattr(chat, "collection_exists", lambda name: name in stores)
    monkeypatch.setattr(chat, "embed_question", lambda emb, q: [0.1, 0.2])
    monkeypatch.setattr(chat, "get_vector_store", lambda emb, name: name)
    monkeypatch.setattr(chat, "retrieve", lambda store, vector, k: stores[store][:k])
    monkeypatch.setattr(chat.answer_cache, "lookup", lambda name, q, v: cache_keys.append(name) or None)
    monkeypatch.setattr(chat.answer_cache, "store", lambda name, *a: cache_keys.append(name))

    def generate(question, docs, llm):
        seen_prompt_docs.extend(d.page_content for d, _ in docs)
        return "Use the library SOP [S1] and the company SOP [S2]."
    monkeypatch.setattr(chat, "generate_answer", generate)

    result = chat.answer_question(collection_name="company", extra_collections=["shared"], question="needle?",
                                  top_k=2, similarity_threshold=None, embeddings=None, llm=None)

    assert seen_prompt_docs == ["library SOP", "company SOP"]  # best two across both, highest first
    assert "secret" not in seen_prompt_docs                    # another company's store is never searched
    assert [s["document_id"] for s in result["sources"]] == ["s1", "c1"]
    assert cache_keys == ["company", "company"]                # cache stays the company's own


def test_a_company_without_documents_still_gets_the_shared_library(monkeypatch):
    monkeypatch.setattr(chat.index_meta, "check_before_query", lambda name: None)
    monkeypatch.setattr(chat, "collection_exists", lambda name: name == "shared")
    monkeypatch.setattr(chat, "embed_question", lambda emb, q: [0.1])
    monkeypatch.setattr(chat, "get_vector_store", lambda emb, name: name)
    monkeypatch.setattr(chat, "retrieve", lambda store, vector, k: [(Document(page_content="lib", metadata={"document_id": "s1"}), 0.8)])
    monkeypatch.setattr(chat.answer_cache, "lookup", lambda *a: None)
    monkeypatch.setattr(chat.answer_cache, "store", lambda *a: None)
    monkeypatch.setattr(chat, "generate_answer", lambda q, docs, llm: "From the library [S1].")

    result = chat.answer_question(collection_name="new_company", extra_collections=["shared"], question="q",
                                  top_k=4, similarity_threshold=None, embeddings=None, llm=None)
    assert [s["document_id"] for s in result["sources"]] == ["s1"]


def test_text_document_replaces_its_earlier_copy_and_tags_every_chunk(monkeypatch):
    import rag.step06_vector_store as vs
    from api import ingest

    deleted, stored = [], []
    monkeypatch.setattr(vs, "delete_document", lambda name, doc_id: deleted.append((name, doc_id)))
    monkeypatch.setattr(ingest, "store_chunks", lambda chunks, emb, name, recreate: stored.append((name, chunks, recreate)))

    text = "\n\n".join(f"Step {i}: check the needle guard and the hook timing before restarting." for i in range(40))
    result = ingest.ingest_text(collection_name="pdf_rag_abc", document_id="doc-1", title="Needle SOP",
                                text=text, chunk_size=300, chunk_overlap=30, embeddings=None)

    assert deleted == [("pdf_rag_abc", "doc-1")]          # an earlier copy is removed first
    name, chunks, recreate = stored[0]
    assert name == "pdf_rag_abc" and recreate is False      # appended next to the other documents
    assert result == {"pages": 1, "chunks": len(chunks)} and len(chunks) > 1
    assert all(c.metadata["document_id"] == "doc-1" and c.metadata["source_file"] == "Needle SOP" for c in chunks)
    assert chunks[0].page_content.startswith("Needle SOP")


def test_deleting_a_document_creates_the_document_id_index_first(monkeypatch):
    """Qdrant Cloud refuses a filter on a field without an index (HTTP 400)."""
    import rag.step06_vector_store as vs

    calls = []

    class FakeClient:
        def collection_exists(self, name): return True
        def create_payload_index(self, name, field_name, field_schema): calls.append(("index", name, field_name, str(field_schema)))
        def delete(self, collection_name, points_selector): calls.append(("delete", collection_name))

    monkeypatch.setattr(vs, "get_client", lambda: FakeClient())
    monkeypatch.setattr(vs.answer_cache, "clear", lambda name: None)
    vs.delete_document("pdf_rag", "doc-1")
    assert calls[0][:3] == ("index", "pdf_rag", "metadata.document_id") and "keyword" in calls[0][3].lower()
    assert calls[1] == ("delete", "pdf_rag")


def test_new_and_existing_collections_get_the_document_id_index():
    from qdrant_client import QdrantClient
    import rag.step06_vector_store as vs

    # Local Qdrant ignores payload indexes, so record the calls instead of reading them back.
    indexed = []

    class Recording(QdrantClient):
        def create_payload_index(self, collection_name, field_name, field_schema, **kw):
            indexed.append((collection_name, field_name))

    client = Recording(":memory:")
    vs.ensure_collection(client, 4, "fresh")
    client.create_collection("older", vectors_config=vs.VectorParams(size=4, distance=vs.Distance.COSINE))
    vs.ensure_collection(client, 4, "older")
    assert indexed == [("fresh", "metadata.document_id"), ("older", "metadata.document_id")]


def test_a_qdrant_refusal_is_reported_as_qdrant_with_its_reason():
    from httpx import Headers
    from qdrant_client.http.exceptions import UnexpectedResponse

    exc = UnexpectedResponse(400, "Bad Request",
                             b'{"status":{"error":"Bad request: Index required but not found for \\"metadata.document_id\\""}}', Headers())
    detail = main.provider_failure_detail(exc)
    assert detail.startswith("Qdrant (the vector store) refused the request (HTTP 400)")
    assert "Index required" in detail


def test_deleting_a_document_and_a_shared_one_clears_every_cache(client, monkeypatch):
    deleted, cleared = [], []
    monkeypatch.setattr(main, "delete_document", lambda c, d: deleted.append((c, d)))
    monkeypatch.setattr(answer_cache, "clear_all", lambda: cleared.append(True))

    r = client.delete("/api/kb/pdf_rag_abc/documents/doc-1", headers=HEADERS)
    assert r.status_code == 204 and deleted == [("pdf_rag_abc", "doc-1")]
    assert cleared == []                                   # its own cache is cleared by delete_document

    r = client.delete("/api/kb/pdf_rag/documents/doc-2?shared=true", headers=HEADERS)
    assert r.status_code == 204 and deleted[-1] == ("pdf_rag", "doc-2")
    assert cleared == [True]                               # company answers may cite the shared document


@pytest.mark.parametrize("path, status", [
    ("/api/kb/pdf_rag_abc/documents/bad%20id", 400),
    ("/api/kb/kb_x__answers/documents/doc-1", 400),
])
def test_delete_rejects_bad_input(client, monkeypatch, path, status):
    monkeypatch.setattr(main, "delete_document", lambda c, d: pytest.fail("must not delete"))
    assert client.delete(path, headers=HEADERS).status_code == status


def test_delete_needs_the_key_and_reports_a_store_failure(client, monkeypatch):
    assert client.delete("/api/kb/pdf_rag_abc/documents/doc-1").status_code == 401

    def boom(c, d):
        raise RuntimeError("qdrant down")
    monkeypatch.setattr(main, "delete_document", boom)
    assert client.delete("/api/kb/pdf_rag_abc/documents/doc-1", headers=HEADERS).status_code == 503
