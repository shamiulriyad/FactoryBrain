"""Multi-tenant RAG service over HTTP - one Qdrant collection per Knowledge Base.

    uvicorn main:app --port 8000          # run from this folder

Called by the BunonBrain API for Ask and agent runs. Each company has its own
collection (`<PYRAG_COLLECTION_NAME>_<company id>`) and the shared library is
`PYRAG_COLLECTION_NAME`; a company's question searches both. Routes:

    GET    /health                                          -> {status, ready, qdrant}
    POST   /api/kb/{collection}/ingest?document_id=&filename=&chunk_size=&chunk_overlap=&replace=&shared=
                                                              -> {pages, chunks, tables, figures, scanned_pages, ...}
      (raw PDF bytes as the request body; text, tables, figures and scanned pages - see rag/multimodal.py)
    GET    /api/kb/{collection}/assets/{asset_id}            -> image/jpeg
      (the picture behind a table/figure source, as returned in `sources[].asset_id`)
    PUT    /api/kb/{collection}/documents/{document_id}  {title, text, shared?}
                                                              -> {pages, chunks}
      (a plain-text Knowledge page document; replaces an earlier copy)
    POST   /api/kb/{collection}/query   {question, top_k?, similarity_threshold?, extra_collections?}
                                                              -> {answer, sources: [...]}
    DELETE /api/kb/{collection}/documents/{document_id}?shared=  -> 204
    DELETE /api/kb/{collection}                              -> 204

Every route is scoped to one `collection` path segment (spec section 13: every
retrieval query MUST filter by the current Knowledge Base) - a caller should
derive it deterministically from the Knowledge Base id (`kb_<guid>`), so a
collection is never guessable/reusable across Knowledge Bases by accident.

This file only exposes api/ingest.py, api/chat.py and the step0N_* pipeline
modules over HTTP - it holds no RAG logic of its own. Needs **Qdrant in server
mode** (`PYRAG_QDRANT_URL`, no `PYRAG_QDRANT_PATH`): embedded on-disk Qdrant allows only one
open handle, so a running service cannot also write to it - in that mode
ingest/query return 501 and you use the `python ingest.py`/`ask.py` CLIs instead
(single global collection, for quick local experimentation only).
"""

import hmac
import os
import re
import tempfile
import traceback
from contextlib import asynccontextmanager
from pathlib import Path
from typing import List, Optional

from fastapi import FastAPI, HTTPException, Request
from fastapi.concurrency import run_in_threadpool
from fastapi.responses import JSONResponse, Response
from pydantic import BaseModel

import config
from api.chat import KnowledgeBaseNotIndexedError, answer_question
from api.health import qdrant_is_healthy
from api.ingest import ScannedPdfError, UnreadablePdfError, ingest_document, ingest_text
from rag import answer_cache, asset_store
from rag.step05_embedding import get_embeddings
from rag.step06_vector_store import delete_collection, delete_document
from rag.step02c_describe_visuals import get_vision_llm
from rag.step10_generate import get_llm

# The embedding model and LLM are process-wide (spec: one embedding model per
# service, configured via .env) and built once. The Qdrant collection is
# per-request (per Knowledge Base), never cached here.
_state: dict = {}


def _ensure_ready() -> None:
    if _state.get("ready"):
        return
    _state["embeddings"] = get_embeddings()   # step 5
    _state["llm"] = get_llm()                 # step 10
    _state["vision"] = get_vision_llm()       # step 2c; None = figures and scans are not read
    _state["ready"] = True


@asynccontextmanager
async def lifespan(_app: FastAPI):
    try:
        _ensure_ready()
    except Exception as exc:  # noqa: BLE001 - reported back on first real request
        print(f"[startup] not ready yet: {exc}")
    yield
    _state.clear()


app = FastAPI(title="BunonBrain - Python PDF RAG service", lifespan=lifespan)

if not config.RAG_API_KEY:
    print("[startup] WARNING: PYRAG_API_KEY is not set - this service accepts unauthenticated "
          "requests. Set PYRAG_API_KEY in .env and send it as the X-Rag-Api-Key header.")


@app.middleware("http")
async def require_api_key(request: Request, call_next):
    """Only callers holding PYRAG_API_KEY may use this service. /health stays open for probes."""
    if config.RAG_API_KEY and request.url.path != "/health":
        supplied = request.headers.get("x-rag-api-key", "")
        if not hmac.compare_digest(supplied.encode(), config.RAG_API_KEY.encode()):
            return JSONResponse({"detail": "Missing or invalid API key."}, status_code=401)
    return await call_next(request)

# Matches collection names derived from a Knowledge Base id
# (`kb_<32 hex chars>`) plus the legacy single-tenant default - guards against
# path traversal in any filesystem-backed operation (embedded Qdrant, meta files).
_COLLECTION_RE = re.compile(r"^[A-Za-z0-9_-]{1,128}$")


def _validate_collection(collection: str) -> str:
    # A name ending in the answer-cache suffix would read or write another
    # collection's cached answers as if they were documents.
    # The same goes for the picture store's suffix.
    if (not _COLLECTION_RE.fullmatch(collection) or collection.endswith(answer_cache.CACHE_SUFFIX)
            or collection.endswith(asset_store.ASSET_SUFFIX)):
        raise HTTPException(status_code=400, detail="Invalid Knowledge Base collection name.")
    return collection


class QueryIn(BaseModel):
    question: str
    top_k: Optional[int] = None
    similarity_threshold: Optional[float] = None
    # False = ignore earlier answers and ask the model again ("ask fresh").
    use_cache: bool = True
    # Other collections searched together with this one, e.g. a company's own
    # store plus the shared library. Cached answers stay keyed on the path's
    # collection, so one company never gets another company's cached answer.
    extra_collections: Optional[List[str]] = None


class TextDocumentIn(BaseModel):
    title: str = ""
    text: str
    # True for the shared library, which other collections search too: every
    # cached answer is then forgotten, not only this collection's.
    shared: bool = False


class SourceOut(BaseModel):
    document_id: Optional[str] = None
    chunk_id: Optional[str] = None
    page: Optional[int] = None
    source: str
    score: float
    excerpt: str = ""
    # "text" for page text; "table" | "chart" | "diagram" | "image" | "figure" | "page_scan"
    # for a chunk read from a visual element. Older clients ignore both fields.
    element_type: Optional[str] = None
    # The picture behind it: GET /api/kb/{collection}/assets/{asset_id}.
    asset_id: Optional[str] = None
    # The collection it came from (this one or one of extra_collections).
    collection: Optional[str] = None


class AnswerOut(BaseModel):
    answer: str
    sources: List[SourceOut]
    # True when this is the stored answer to an earlier, equivalent question (no LLM call).
    cached: bool = False
    cached_question: Optional[str] = None
    cached_at: Optional[str] = None


class IngestOut(BaseModel):
    pages: int
    chunks: int
    tables: int = 0
    figures: int = 0
    scanned_pages: int = 0
    # Pictures/figures/scans not read: no vision model, a failed call, or over the limit.
    visuals_skipped: int = 0


@app.get("/health")
def health() -> dict:
    return {
        "status": "ok",
        "ready": bool(_state.get("ready")),
        "qdrant": "healthy" if qdrant_is_healthy() else "down",
        # Which model actually answers, so the app can label answers correctly
        # (names only, no keys).
        "llm_provider": config.LLM_PROVIDER,
        "llm_model": config.LLM_MODEL,
        # Whether PDFs' tables, figures and scanned pages are read, and by which model.
        "multimodal": config.MULTIMODAL,
        "vision_ready": _state.get("vision") is not None,
        "vision_model": f"{config.VISION_PROVIDER}/{config.VISION_MODEL}" if config.MULTIMODAL else None,
    }


def _require_server_mode() -> None:
    if config.QDRANT_PATH:
        raise HTTPException(
            status_code=501,
            detail=(
                "This endpoint needs Qdrant in server mode. Clear PYRAG_QDRANT_PATH and set "
                "PYRAG_QDRANT_URL in .env (`docker run -p 6333:6333 qdrant/qdrant`), or use the single-document "
                "CLI fallback: `python ingest.py --pdf <file> --recreate`."
            ),
        )


_MAX_UPLOAD_BYTES = config.MAX_UPLOAD_MB * 1024 * 1024


async def _stream_body_to_file(request: Request, dest: Path) -> int:
    """Write the request body to `dest` in chunks, enforcing the size cap. Never holds
    the whole PDF in memory. Raises 413 as soon as the limit is crossed, or 400 if the
    bytes are not a PDF (no %PDF- header)."""
    size = 0
    checked_header = False
    with dest.open("wb") as out:
        async for chunk in request.stream():
            if not checked_header and chunk:
                checked_header = True
                if not chunk.startswith(b"%PDF-"):
                    raise HTTPException(status_code=400, detail="That file is not a valid PDF.")
            size += len(chunk)
            if size > _MAX_UPLOAD_BYTES:
                raise HTTPException(
                    status_code=413,
                    detail=f"PDF exceeds the configured upload limit of "
                           f"{config.MAX_UPLOAD_MB} MB (set PYRAG_MAX_UPLOAD_MB to change it).",
                )
            out.write(chunk)
    return size


@app.post("/api/kb/{collection}/ingest", response_model=IngestOut)
async def ingest(
    collection: str, request: Request,
    document_id: str, filename: str = "upload.pdf",
    chunk_size: int = 0, chunk_overlap: int = 0,
    replace: bool = False, shared: bool = False,
) -> IngestOut:
    """Steps 1-6 for one document, appended onto `collection` (one Qdrant collection
    per Knowledge Base). The PDF is the raw request body (streamed to a temp file).

    `replace`: remove an earlier copy of `document_id` first (a resend never
    duplicates chunks). `shared`: the shared library, which every company searches,
    so every collection's cached answers are forgotten."""
    _require_server_mode()
    collection = _validate_collection(collection)
    if not _DOCUMENT_ID_RE.fullmatch(document_id):
        raise HTTPException(status_code=400, detail="Invalid document id.")

    safe_name = Path(filename).name or "upload.pdf"
    if not safe_name.lower().endswith(".pdf"):
        raise HTTPException(status_code=400, detail="Only .pdf files are supported.")

    tmp_dir = Path(tempfile.gettempdir()) / "rag-starter-ingest"
    tmp_dir.mkdir(parents=True, exist_ok=True)
    fd, tmp_name = tempfile.mkstemp(suffix=".pdf", dir=tmp_dir)
    os.close(fd)
    tmp_path = Path(tmp_name)

    try:
        written = await _stream_body_to_file(request, tmp_path)
        if written == 0:
            raise HTTPException(status_code=400, detail="Empty request body - no PDF received.")

        _ensure_ready()
        # Blocking (PDF parse + embeddings + Qdrant) - keep it off the event loop so
        # /health and /query stay responsive during a long ingest.
        result = await run_in_threadpool(
            ingest_document,
            collection_name=collection,
            document_id=document_id,
            pdf_path=tmp_path,
            filename=safe_name,
            chunk_size=chunk_size or config.CHUNK_SIZE,
            chunk_overlap=chunk_overlap or config.CHUNK_OVERLAP,
            embeddings=_state["embeddings"],
            vision_llm=_state.get("vision"),
            replace=replace,
        )
        if shared:
            answer_cache.clear_all()
        return IngestOut(**result)
    except (ScannedPdfError, UnreadablePdfError) as exc:
        raise HTTPException(status_code=422, detail=str(exc)) from exc
    except HTTPException:
        raise
    except Exception as exc:  # noqa: BLE001
        raise HTTPException(status_code=500, detail=f"Ingestion failed: {exc}") from exc
    finally:
        tmp_path.unlink(missing_ok=True)


@app.post("/api/kb/{collection}/query", response_model=AnswerOut)
def query(collection: str, body: QueryIn) -> AnswerOut:
    collection = _validate_collection(collection)
    question = body.question.strip()
    if not question:
        raise HTTPException(status_code=400, detail="question is required")
    extra = [_validate_collection(c) for c in (body.extra_collections or [])]
    if len(extra) > _MAX_EXTRA_COLLECTIONS:
        raise HTTPException(status_code=400, detail=f"At most {_MAX_EXTRA_COLLECTIONS} extra collections.")

    try:
        _ensure_ready()
    except Exception as exc:  # noqa: BLE001
        raise HTTPException(status_code=503, detail=f"RAG service not ready: {exc}") from exc

    try:
        result = answer_question(
            collection_name=collection,
            extra_collections=[c for c in extra if c != collection],
            question=question,
            top_k=body.top_k or config.TOP_K,
            similarity_threshold=body.similarity_threshold,
            embeddings=_state["embeddings"],
            llm=_state["llm"],
            use_cache=body.use_cache,
        )
    except KnowledgeBaseNotIndexedError as exc:
        raise HTTPException(status_code=503, detail=str(exc)) from exc
    except Exception as exc:  # noqa: BLE001 - an AI provider or Qdrant call failed
        traceback.print_exc()
        raise HTTPException(status_code=503, detail=provider_failure_detail(exc)) from exc

    return AnswerOut(**result)


def _provider_status(exc: BaseException) -> Optional[int]:
    """The HTTP status an AI provider answered with, looking through wrapped exceptions
    (langchain re-raises the OpenAI SDK's error, Google's client uses `.code`)."""
    seen = set()
    while exc is not None and id(exc) not in seen:
        seen.add(id(exc))
        for attr in ("status_code", "code"):
            value = getattr(exc, attr, None)
            if isinstance(value, int) and 100 <= value <= 599:
                return value
        exc = exc.__cause__ or exc.__context__
    return None


def _provider_name(exc: BaseException) -> str:
    module = type(exc).__module__ or ""
    if "qdrant" in module:
        return "Qdrant (the vector store)"
    if "openai" in module:
        return "OpenAI"
    if "google" in module:
        return "Google Gemini"
    return "The AI provider"


def _qdrant_reason(exc: BaseException) -> str:
    """The error text from a Qdrant HTTP error body ({"status": {"error": "..."}}), shortened."""
    content = getattr(exc, "content", b"") or b""
    try:
        import json
        reason = (json.loads(content).get("status") or {}).get("error") or ""
    except Exception:  # noqa: BLE001 - not JSON
        reason = ""
    return reason.strip()[:200]


def provider_failure_detail(exc: BaseException) -> str:
    """A message for the caller saying why no answer came back. Built from the status
    code and a few keywords only: never the provider's own text, which can echo
    part of an API key."""
    status = _provider_status(exc)
    name = _provider_name(exc)
    text = str(exc).lower()
    if name.startswith("Qdrant") and status is not None:
        # Qdrant's own reason ("Index required ...") never holds a key and says what to fix.
        reason = _qdrant_reason(exc)
        return f"{name} refused the request (HTTP {status})" + (f": {reason}" if reason else ".")
    if status == 429 and any(w in text for w in ("credit", "quota", "billing", "insufficient")):
        return (f"{name} is out of credits or quota, so no answer can be written. "
                "Add credits to that account (or switch PYRAG_LLM_PROVIDER) and try again.")
    if status == 429:
        return f"{name} is rate-limiting requests. Try again in a minute."
    if status in (401, 403):
        return f"{name} rejected this service's API key. Check the key set on the RAG service."
    if status is not None:
        return f"{name} failed to answer (HTTP {status}). Try again shortly."
    return f"Answering failed ({type(exc).__name__}). See the RAG service log."


_MAX_EXTRA_COLLECTIONS = 3
_MAX_TEXT_CHARS = 1_000_000
_DOCUMENT_ID_RE = re.compile(r"^[A-Za-z0-9_.:-]{1,128}$")


# Only {pages, chunks}, as before: a text document has no tables or figures to count.
@app.put("/api/kb/{collection}/documents/{document_id}", response_model=IngestOut, response_model_exclude_unset=True)
async def put_text_document(collection: str, document_id: str, body: TextDocumentIn) -> IngestOut:
    """Store one plain-text document (a BunonBrain Knowledge page document) in
    `collection`, replacing any earlier copy with the same id."""
    _require_server_mode()
    collection = _validate_collection(collection)
    if not _DOCUMENT_ID_RE.fullmatch(document_id):
        raise HTTPException(status_code=400, detail="Invalid document id.")
    if not body.text.strip():
        raise HTTPException(status_code=400, detail="The document has no text.")
    if len(body.text) > _MAX_TEXT_CHARS:
        raise HTTPException(status_code=413, detail=f"The document is longer than {_MAX_TEXT_CHARS} characters.")

    try:
        _ensure_ready()
        result = await run_in_threadpool(
            ingest_text,
            collection_name=collection,
            document_id=document_id,
            title=body.title[:300],
            text=body.text,
            chunk_size=config.CHUNK_SIZE,
            chunk_overlap=config.CHUNK_OVERLAP,
            embeddings=_state["embeddings"],
        )
    except Exception as exc:  # noqa: BLE001 - an AI provider or Qdrant call failed
        traceback.print_exc()
        raise HTTPException(status_code=503, detail=provider_failure_detail(exc)) from exc
    if body.shared:
        answer_cache.clear_all()
    return IngestOut(**result)


@app.get("/api/kb/{collection}/assets/{asset_id}")
def get_asset(collection: str, asset_id: str) -> Response:
    """The picture behind a table/figure/scan source of this Knowledge Base. Only the
    collection it was stored in serves it, so one company can't read another's."""
    collection = _validate_collection(collection)
    if not asset_store.is_valid_asset_id(asset_id):
        raise HTTPException(status_code=400, detail="Invalid asset id.")
    try:
        found = asset_store.get(collection, asset_id)
    except Exception as exc:  # noqa: BLE001 - Qdrant unreachable
        raise HTTPException(status_code=503, detail=provider_failure_detail(exc)) from exc
    if found is None:
        raise HTTPException(status_code=404, detail="No such picture in this Knowledge Base.")
    data, mime = found
    return Response(content=data, media_type=mime, headers={"Cache-Control": "private, max-age=86400"})


@app.delete("/api/kb/{collection}/documents/{document_id}", status_code=204)
def delete_document_route(collection: str, document_id: str, shared: bool = False) -> None:
    """Remove one document's chunks and pictures; 204 also when it was never stored.
    `shared`: the shared library, which every company's questions search, so every
    company's cached answers go too (they may cite it)."""
    collection = _validate_collection(collection)
    if not _DOCUMENT_ID_RE.fullmatch(document_id):
        raise HTTPException(status_code=400, detail="Invalid document id.")
    try:
        delete_document(collection, document_id)
    except Exception as exc:  # noqa: BLE001 - a Qdrant call failed
        traceback.print_exc()
        raise HTTPException(status_code=503, detail=provider_failure_detail(exc)) from exc
    if shared:
        answer_cache.clear_all()


@app.delete("/api/kb/{collection}", status_code=204)
def delete_collection_route(collection: str) -> None:
    collection = _validate_collection(collection)
    delete_collection(collection)
