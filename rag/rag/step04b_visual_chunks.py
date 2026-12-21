"""STEP 4b - Chunks for tables, figures and pictures.

Each visual element from steps 2b/2c becomes one or more text chunks, stored next
to the page-text chunks in the same collection and embedded by the same model.
The metadata says what the chunk came from:

    element_type  "table" | "chart" | "diagram" | "image" | "figure" | "page_scan"
                  (page-text chunks have none, which means "text")
    asset_id      id of the stored picture (rag/asset_store.py), when there is one
    page_number   as for text chunks

A long table is split by rows, and every piece repeats the header row so each one
still makes sense on its own.
"""

from __future__ import annotations

from typing import Dict, List

from langchain_core.documents import Document
from langchain_text_splitters import RecursiveCharacterTextSplitter

from rag.step02b_extract_visuals import KIND_IMAGE, KIND_PAGE_SCAN, KIND_TABLE, VisualElement
from rag.step04_chunking import SEPARATORS

# The model's category -> the element type shown to users and the answering model.
_TYPE_BY_CATEGORY: Dict[str, str] = {
    "chart": "chart", "graph": "chart",
    "diagram": "diagram", "flowchart": "diagram", "map": "diagram",
    "table": "table",
    "photo": "image", "drawing": "image", "screenshot": "image", "text": "image",
}
LABELS = {
    "table": "Table", "chart": "Chart", "diagram": "Diagram", "image": "Picture",
    "figure": "Figure", "page_scan": "Scanned page",
}


def element_type(element: VisualElement) -> str:
    if element.kind in (KIND_TABLE, KIND_PAGE_SCAN):
        return element.kind
    found = _TYPE_BY_CATEGORY.get(element.category)
    if found:
        return found
    return "image" if element.kind == KIND_IMAGE else "figure"


def _metadata(element: VisualElement, kind: str) -> dict:
    meta = {"page": element.page_number - 1, "page_number": element.page_number, "element_type": kind}
    if element.asset_id:
        meta["asset_id"] = element.asset_id
    return meta


def _table_chunks(element: VisualElement, chunk_size: int) -> List[Document]:
    lines = element.markdown.splitlines()
    header, rows = lines[:2], lines[2:]
    title = element.title or ""
    if title.lower().startswith("table"):                  # a caption like "Table 3: Defect points"
        intro = f"{title} (page {element.page_number})"
    else:
        intro = f"Table on page {element.page_number}" + (f": {title}" if title else "")
    if element.nearby_text and not title:
        intro += f"\nNearby text: {element.nearby_text[:300]}"
    budget = max(chunk_size - len(intro) - sum(len(h) + 1 for h in header), 200)

    pieces: List[List[str]] = [[]]
    used = 0
    for row in rows:
        if pieces[-1] and used + len(row) + 1 > budget:
            pieces.append([])
            used = 0
        pieces[-1].append(row)
        used += len(row) + 1

    total = len(pieces)
    chunks = []
    for i, piece in enumerate(pieces, start=1):
        part = f" (part {i} of {total})" if total > 1 else ""
        body = "\n".join([intro + part, *header, *piece])
        chunks.append(Document(page_content=body, metadata=_metadata(element, "table")))
    return chunks


def _figure_text(element: VisualElement, kind: str) -> str:
    label = LABELS.get(kind, "Figure")
    parts = [f"{label} on page {element.page_number}" + (f": {element.title}" if element.title else "")]
    if element.description:
        parts.append(element.description)
    if element.visible_text:
        parts.append(f"Text in the {label.lower()}: {element.visible_text}")
    if element.nearby_text:
        parts.append(f"Nearby text: {element.nearby_text[:400]}")
    return "\n".join(parts)


def visual_chunks(elements: List[VisualElement], chunk_size: int, chunk_overlap: int) -> List[Document]:
    """Chunks for every kept table/picture/figure (scanned pages are handled as page
    text by the caller). Elements marked `skipped` produce nothing."""
    splitter = RecursiveCharacterTextSplitter(
        chunk_size=max(chunk_size * 2, 800), chunk_overlap=chunk_overlap, separators=SEPARATORS,
    )
    chunks: List[Document] = []
    for element in elements:
        if element.skipped or element.kind == KIND_PAGE_SCAN:
            continue
        if element.kind == KIND_TABLE:
            chunks += _table_chunks(element, chunk_size)
            continue
        kind = element_type(element)
        text = _figure_text(element, kind)
        # One description is usually one chunk; a very long one is split, each piece
        # keeping the same asset id so it still leads back to the picture.
        for piece in splitter.split_text(text):
            chunks.append(Document(page_content=piece, metadata=_metadata(element, kind)))
    print(f"[4b] Visual    : {len(chunks)} chunks from tables, figures and pictures")
    return chunks


def scan_pages(elements: List[VisualElement], filename: str) -> List[Document]:
    """Transcribed scanned pages as page Documents, ready for steps 3-4 like any page."""
    pages = []
    for element in elements:
        if element.kind != KIND_PAGE_SCAN or element.skipped or not element.description.strip():
            continue
        meta = _metadata(element, KIND_PAGE_SCAN)
        meta["source_file"] = filename
        pages.append(Document(page_content=element.description, metadata=meta))
    return pages
