"""Steps 2-4 for one PDF, text and visuals together.

    2   text layer per page           step02_extract_text   (unchanged)
    2b  tables, pictures, figures,    step02b_extract_visuals
        scanned pages
    2c  vision model reads them       step02c_describe_visuals
    3   cleaning                      step03_clean_text     (unchanged; scanned pages
                                                             join as transcribed text)
    4   page-text chunks              step04_chunking       (unchanged)
    4b  table/figure chunks           step04b_visual_chunks

With PYRAG_MULTIMODAL=false, steps 2b-2c-4b are skipped and the result is exactly
the text-only pipeline's. Used by api/ingest.py (HTTP) and ingest.py (CLI).
"""

from __future__ import annotations

import uuid
from dataclasses import asdict, dataclass
from pathlib import Path
from typing import Dict, List, Tuple

from langchain_core.documents import Document

import config
from rag.step02b_extract_visuals import KIND_PAGE_SCAN, VisualStats, extract_visual_elements
from rag.step02c_describe_visuals import describe_elements
from rag.step03_clean_text import clean_documents
from rag.step04_chunking import chunk_documents
from rag.step04b_visual_chunks import element_type, scan_pages, visual_chunks


@dataclass
class PdfChunks:
    chunks: List[Document]
    # (asset_id, jpeg, info) for rag/asset_store.put_many
    assets: List[Tuple[str, bytes, dict]]
    pages: int
    text_chars: int
    tables: int = 0
    figures: int = 0          # pictures + drawn figures that were described and indexed
    scanned_pages: int = 0    # scanned pages that were transcribed
    visuals_skipped: int = 0  # not read: no vision model, a failed call, or over the per-document limit

    def counts(self) -> Dict[str, int]:
        data = asdict(self)
        for key in ("chunks", "assets", "text_chars"):
            data.pop(key)
        return data


def build_pdf_chunks(
    pdf_path: Path, raw_pages: List[Document], *, filename: str,
    chunk_size: int, chunk_overlap: int, vision_llm=None,
) -> PdfChunks:
    """Chunks (text + visual) for one PDF whose step-2 pages are `raw_pages`.
    Chunk ids run 0..n-1 across all of them. Nothing is stored here."""
    elements, stats = [], VisualStats()
    if config.MULTIMODAL:
        try:
            elements, stats = extract_visual_elements(pdf_path, raw_pages)
        except Exception as exc:  # noqa: BLE001 - visuals are extra; the text still gets indexed
            print(f"    ! visual extraction failed for the whole file ({type(exc).__name__}: {exc})")
        describe_elements(elements, vision_llm, filename)

    # Keep the pictures of everything that will be indexed.
    for element in elements:
        if not element.skipped and element.image:
            element.asset_id = uuid.uuid4().hex

    scanned = scan_pages(elements, filename)
    scanned_numbers = {d.metadata["page_number"] for d in scanned}
    pages = clean_documents([p for p in raw_pages if p.metadata.get("page_number") not in scanned_numbers] + scanned)
    pages.sort(key=lambda d: d.metadata.get("page_number") or 0)

    chunks = chunk_documents(pages, chunk_size, chunk_overlap)
    chunks += visual_chunks(elements, chunk_size, chunk_overlap)
    for i, chunk in enumerate(chunks):
        chunk.metadata["chunk_id"] = i
        chunk.metadata.setdefault("source_file", filename)

    assets = [
        (e.asset_id, e.image, {"page_number": e.page_number, "element_type": element_type(e),
                               "width": e.width, "height": e.height, "title": e.title[:200]})
        for e in elements if e.asset_id
    ]
    visual = [e for e in elements if e.kind not in ("table", KIND_PAGE_SCAN)]
    result = PdfChunks(
        chunks=chunks,
        assets=assets,
        pages=len(raw_pages),
        text_chars=sum(len(p.page_content) for p in pages),
        tables=stats.tables,
        figures=sum(1 for e in visual if not e.skipped),
        scanned_pages=len(scanned),
        visuals_skipped=stats.over_limit + sum(
            1 for e in elements if e.skipped and e.kind != "table" and not _left_out_on_purpose(e)),
    )
    return result


def _left_out_on_purpose(element) -> bool:
    """The vision model read it and called it a logo/ornament: not a loss."""
    return bool(element.category) and element.category in ("logo", "decoration", "icon", "blank", "text")
