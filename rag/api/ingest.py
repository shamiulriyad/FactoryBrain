"""Orchestrates steps 1-6 for one document, scoped to one Knowledge Base's Qdrant
collection. Called by api routes in main.py - holds the multi-tenant wiring, not
pipeline logic (that stays in rag/rag/step0N_*.py, reused as-is)."""

from pathlib import Path
from typing import Dict

import config
from rag import asset_store
from rag.multimodal import build_pdf_chunks
from rag.step01_load_pdf import load_pdf
from rag.step02_extract_text import extract_text
from rag.step03_clean_text import clean_documents
from rag.step04_chunking import chunk_documents
from rag.step06_vector_store import delete_document, store_chunks


class ScannedPdfError(ValueError):
    """Raised when a PDF has little/no extractable text (spec: scanned PDFs need OCR)."""


class UnreadablePdfError(ValueError):
    """Raised when the file cannot be parsed as a PDF at all (corrupt, truncated, encrypted).
    Deterministic: retrying the same bytes will never help, so it is reported as a 4xx."""


def ingest_document(
    *, collection_name: str, document_id: str, pdf_path: Path, filename: str,
    chunk_size: int, chunk_overlap: int, embeddings, vision_llm=None, replace: bool = False,
) -> Dict[str, int]:
    """Extract, clean, chunk, embed and store one PDF into `collection_name`:
    its text, and (PYRAG_MULTIMODAL) its tables, figures, pictures and scanned pages.

    Appends onto the collection (recreate=False) - a Knowledge Base holds many
    documents, so a new upload must not erase the others. Each chunk is tagged
    with `document_id` so it can be deleted independently later (see
    step06_vector_store.delete_document). With `replace`, an earlier copy of the
    same document is removed first - but only once the new one has been read, so
    a failure leaves the old copy searchable.
    """
    try:
        raw_pages = extract_text(load_pdf(pdf_path))                    # 1-2
    except Exception as exc:  # noqa: BLE001 - any parser failure means the file is unusable
        raise UnreadablePdfError(
            "This PDF could not be read - it may be corrupt, truncated or password-protected. "
            "Re-export it from the original program and try again."
        ) from exc
    if not raw_pages:
        raise UnreadablePdfError(
            "This PDF contains no readable pages - it may be corrupt or empty. "
            "Re-export it from the original program and try again."
        )

    built = build_pdf_chunks(                                           # 2b-2c, 3, 4, 4b
        pdf_path, raw_pages, filename=filename,
        chunk_size=chunk_size, chunk_overlap=chunk_overlap, vision_llm=vision_llm,
    )
    # Too little to index: no text layer worth the name and no table/figure either.
    if not built.chunks or (built.text_chars < config.MIN_TEXT_CHARS and not (built.tables or built.figures)):
        hint = ("OCR is required before indexing." if not config.MULTIMODAL or vision_llm is None
                else "Its pages could not be read by the vision model either.")
        raise ScannedPdfError(f"This PDF appears to be scanned/image-based. {hint}")

    for chunk in built.chunks:
        chunk.metadata["document_id"] = document_id
        chunk.metadata["source_file"] = filename

    if replace:
        delete_document(collection_name, document_id)                   # chunks + pictures + cached answers
    if built.assets:
        try:
            asset_store.put_many(collection_name, document_id, built.assets)
        except Exception as exc:  # noqa: BLE001 - the descriptions still answer questions
            print(f"    ! pictures not stored ({type(exc).__name__}: {exc}); indexing the text only")
            for chunk in built.chunks:
                chunk.metadata.pop("asset_id", None)
    store_chunks(built.chunks, embeddings, collection_name, recreate=False)  # 5 (embeddings passed in) + 6

    return {"pages": built.pages, "chunks": len(built.chunks), **{
        k: v for k, v in built.counts().items() if k != "pages"}}


def ingest_text(
    *, collection_name: str, document_id: str, title: str, text: str,
    chunk_size: int, chunk_overlap: int, embeddings,
) -> Dict[str, int]:
    """Chunk, embed and store one plain-text document (a Knowledge page document sent
    by the BunonBrain API) into `collection_name`, replacing any earlier copy of the
    same `document_id` - sending a document twice never duplicates its chunks."""
    from langchain_core.documents import Document

    from rag.step06_vector_store import delete_document

    body = (text or "").strip()
    if not body:
        raise ValueError("The document has no text.")

    page = Document(page_content=f"{title.strip()}\n\n{body}" if title.strip() else body, metadata={})
    chunks = chunk_documents(clean_documents([page]), chunk_size, chunk_overlap)
    for chunk in chunks:
        chunk.metadata["document_id"] = document_id
        chunk.metadata["source_file"] = title.strip() or document_id
        chunk.metadata.pop("page_number", None)

    delete_document(collection_name, document_id)
    store_chunks(chunks, embeddings, collection_name, recreate=False)
    return {"pages": 1, "chunks": len(chunks)}
