"""STEP 2b - Visual elements: tables, pictures, vector figures and scanned pages.

Step 2 reads the text layer. This step finds what that misses, page by page, with
PyMuPDF only (no extra dependency, no model call):

  table      ruled tables (`page.find_tables`), kept as Markdown rows
  image      raster pictures: photos, scanned charts, screenshots
  figure     vector drawings: charts, graphs and diagrams drawn as paths
             (`page.cluster_drawings`) - common in PDFs exported from Excel/Word
  page_scan  a page with (almost) no text layer but a picture on it: a scan

Every element carries a JPEG crop of its area on the page (axis labels and
overlaid text included, because the page is rendered, not the raw image), which
step 2c sends to the vision model and which is kept for the answer step and for
showing the source.

Logos, icons and other ornaments are left out: anything small, and any picture
repeated on most pages. A problem on one page never stops the others.
"""

from __future__ import annotations

from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path
from typing import Dict, List, Optional, Tuple

import pymupdf
from langchain_core.documents import Document

import config

# A page whose text layer holds less than this is treated as a scan if it shows a picture.
SCAN_TEXT_CHARS = 40
# A drawing needs at least this many paths to be a chart/diagram rather than a box or a rule.
MIN_DRAWING_PATHS = 8
# Smallest side, in points (72 per inch), of a picture or drawing worth reading.
MIN_SIDE_PT = 60
# Text read around an element for the vision model (captions, labels).
NEARBY_MARGIN_PT = 50
NEARBY_CHARS = 800
RENDER_DPI = 150

KIND_TABLE = "table"
KIND_IMAGE = "image"
KIND_FIGURE = "figure"
KIND_PAGE_SCAN = "page_scan"


@dataclass
class VisualElement:
    kind: str                         # table | image | figure | page_scan
    page_number: int                  # 1-based, like step 2
    bbox: Tuple[float, float, float, float]
    image: Optional[bytes] = None     # JPEG crop of the element
    width: int = 0
    height: int = 0
    markdown: str = ""                # tables only
    nearby_text: str = ""
    # Filled in by step 2c (vision model) or kept empty when it is not used.
    category: str = ""                # chart | diagram | photo | table | ... as the model saw it
    title: str = ""
    description: str = ""
    visible_text: str = ""
    asset_id: str = ""                # set when the picture is stored (rag/asset_store.py)
    skipped: bool = False             # the model said it is a logo/ornament, or it failed
    meta: Dict = field(default_factory=dict)


@dataclass
class VisualStats:
    tables: int = 0
    images: int = 0
    figures: int = 0
    scanned_pages: int = 0
    over_limit: int = 0               # found but past MAX_FIGURES_PER_DOC / MAX_SCAN_PAGES_PER_DOC
    page_errors: int = 0


# --------------------------------------------------------------------------- helpers

def _render(page, rect: pymupdf.Rect) -> Tuple[bytes, int, int]:
    """JPEG of `rect` on `page`, longest side at most ASSET_MAX_SIDE pixels."""
    longest_pt = max(rect.width, rect.height, 1.0)
    dpi = max(36, min(RENDER_DPI, int(config.ASSET_MAX_SIDE * 72 / longest_pt)))
    pix = page.get_pixmap(clip=rect, dpi=dpi, alpha=False)
    data = pix.tobytes("jpeg", jpg_quality=config.ASSET_JPEG_QUALITY)
    return data, pix.width, pix.height


def _pad(rect: pymupdf.Rect, page_rect: pymupdf.Rect, pad: float) -> pymupdf.Rect:
    return pymupdf.Rect(rect.x0 - pad, rect.y0 - pad, rect.x1 + pad, rect.y1 + pad) & page_rect


def _overlap(a: pymupdf.Rect, b: pymupdf.Rect) -> float:
    """Share of `a`'s area that lies inside `b`."""
    inter = pymupdf.Rect(a) & b
    if inter.is_empty or a.is_empty:
        return 0.0
    return (inter.width * inter.height) / max(a.width * a.height, 1e-6)


def _same_area(a: pymupdf.Rect, b: pymupdf.Rect, share: float = 0.5) -> bool:
    """Most of one rectangle lies inside the other. Both ways round: a table's box
    can be tighter than its ruled grid, and a picture can be framed by lines."""
    return _overlap(a, b) > share or _overlap(b, a) > share


def _nearby_text(page, rect: pymupdf.Rect) -> str:
    """Text inside the element and just above/below it: labels and the caption."""
    area = pymupdf.Rect(page.rect.x0, rect.y0 - NEARBY_MARGIN_PT, page.rect.x1, rect.y1 + NEARBY_MARGIN_PT) & page.rect
    text = " ".join(page.get_text("text", clip=area).split())
    return text[:NEARBY_CHARS]


def _big_enough(rect: pymupdf.Rect, page_area: float) -> bool:
    return (rect.width >= MIN_SIDE_PT and rect.height >= MIN_SIDE_PT
            and rect.width * rect.height >= config.MIN_FIGURE_AREA * page_area)


def table_markdown(rows: List[List[Optional[str]]]) -> str:
    """Markdown for table rows: empty columns dropped, cell line breaks flattened.
    The first row is the header. Returns "" when fewer than 2 rows/columns hold text."""
    clean = [[" ".join((c or "").split()).replace("|", "/") for c in row] for row in rows if row]
    if not clean:
        return ""
    width = max(len(r) for r in clean)
    clean = [r + [""] * (width - len(r)) for r in clean]
    keep = [j for j in range(width) if any(r[j] for r in clean)]
    clean = [[r[j] for j in keep] for r in clean if any(r[j] for j in keep)]
    if len(clean) < 2 or len(keep) < 2:
        return ""
    lines = ["| " + " | ".join(clean[0]) + " |", "|" + "---|" * len(keep)]
    lines += ["| " + " | ".join(r) + " |" for r in clean[1:]]
    return "\n".join(lines)


def _table_rows(page, table) -> Tuple[List[List[str]], str]:
    """(rows, title) of a detected table. Each cell's text is read from its box on
    the page: PyMuPDF's own `extract()` can drop the spaces inside a cell. A header
    PyMuPDF found above the table counts as the header row when it fills at least
    two columns; a single line there is a caption, returned as the title."""
    rows = [[" ".join(page.get_text("text", clip=cell).split()) if cell else "" for cell in row.cells]
            for row in table.rows]
    title = ""
    header = getattr(table, "header", None)
    if header is not None and getattr(header, "external", False):
        names = [" ".join((n or "").split()) for n in header.names]
        filled = [n for n in names if n]
        if len(filled) >= 2:
            rows.insert(0, names)
        elif filled:
            title = filled[0]
    return rows, title


def _repeated_images(doc) -> set:
    """Pictures shown on most pages (logos, letterheads, backgrounds)."""
    if doc.page_count < 3:
        return set()
    counts: Counter = Counter()
    for page in doc:
        try:
            counts.update({img[0] for img in page.get_images(full=True)})
        except Exception:  # noqa: BLE001
            continue
    limit = max(3, int(doc.page_count * 0.5))
    return {xref for xref, n in counts.items() if n >= limit}


# --------------------------------------------------------------------------- per page

def _page_elements(page, page_number: int, text_chars: int, repeated: set, seen_xrefs: set) -> List[VisualElement]:
    page_rect = page.rect
    page_area = page_rect.width * page_rect.height
    found: List[VisualElement] = []

    images = []
    for info in page.get_image_info(xrefs=True):
        rect = pymupdf.Rect(info["bbox"]) & page_rect
        if rect.is_empty:
            continue
        images.append((info.get("xref", 0), rect))

    # A scan: no real text layer, but a picture covering a good part of the page.
    coverage = sum(r.width * r.height for _, r in images) / max(page_area, 1.0)
    if text_chars < SCAN_TEXT_CHARS and (coverage >= 0.3 or len(page.get_drawings()) >= 50):
        data, w, h = _render(page, page_rect)
        return [VisualElement(KIND_PAGE_SCAN, page_number, tuple(page_rect), data, w, h)]

    tables: List[pymupdf.Rect] = []
    try:
        for table in page.find_tables().tables:
            rows, title = _table_rows(page, table)
            md = table_markdown(rows)
            if not md:
                continue
            rect = pymupdf.Rect(table.bbox)
            tables.append(rect)
            data, w, h = _render(page, _pad(rect, page_rect, 6))
            found.append(VisualElement(KIND_TABLE, page_number, tuple(rect), data, w, h, markdown=md,
                                       title=title[:200], nearby_text=_nearby_text(page, rect)))
    except Exception as exc:  # noqa: BLE001 - table detection is best effort
        print(f"    ! page {page_number}: table detection failed ({type(exc).__name__})")

    pictures: List[pymupdf.Rect] = []
    for xref, rect in images:
        if xref in repeated or not _big_enough(rect, page_area):
            continue
        # A full-page picture under a real text layer is a background (or an OCR'd scan).
        if rect.width * rect.height > 0.85 * page_area and text_chars >= 200:
            continue
        if xref and xref in seen_xrefs:
            continue
        if any(_overlap(rect, t) > 0.6 for t in tables):
            continue
        if xref:
            seen_xrefs.add(xref)
        pictures.append(rect)
        data, w, h = _render(page, _pad(rect, page_rect, 4))
        found.append(VisualElement(KIND_IMAGE, page_number, tuple(rect), data, w, h,
                                   nearby_text=_nearby_text(page, rect)))

    try:
        drawings = page.get_drawings()
        clusters = page.cluster_drawings(drawings=drawings) if drawings else []
    except Exception:  # noqa: BLE001
        clusters, drawings = [], []
    for rect in clusters:
        rect = pymupdf.Rect(rect) & page_rect
        if not _big_enough(rect, page_area) or rect.width * rect.height > 0.8 * page_area:
            continue                                       # tiny, or a page frame
        if any(_same_area(rect, t) for t in tables) or any(_same_area(rect, p) for p in pictures):
            continue                                       # a table's grid, or lines drawn over a picture
        # By midpoint: a straight axis or grid line has an empty (zero-height) rect,
        # which `intersects` would never count.
        near = _pad(rect, page_rect, 2)
        paths = sum(1 for d in drawings if pymupdf.Point((d["rect"].x0 + d["rect"].x1) / 2,
                                                          (d["rect"].y0 + d["rect"].y1) / 2) in near)
        if paths < MIN_DRAWING_PATHS:
            continue                                       # a box around text, not a chart
        padded = _pad(rect, page_rect, 14)                 # axis labels sit just outside the lines
        data, w, h = _render(page, padded)
        found.append(VisualElement(KIND_FIGURE, page_number, tuple(rect), data, w, h,
                                   nearby_text=_nearby_text(page, rect)))

    found.sort(key=lambda e: (e.bbox[1], e.bbox[0]))
    return found


# --------------------------------------------------------------------------- whole document

def extract_visual_elements(pdf_path: Path, pages: List[Document]) -> Tuple[List[VisualElement], VisualStats]:
    """Every table, picture, vector figure and scanned page in the PDF.

    `pages` is step 2's output (one Document per page, repaired text), used to tell
    a scanned page from a page with a real text layer. Figures past
    MAX_FIGURES_PER_DOC and scans past MAX_SCAN_PAGES_PER_DOC are dropped and
    counted in `over_limit`; tables cost nothing and are always kept.
    """
    text_chars = {p.metadata.get("page_number"): len(p.page_content.strip()) for p in pages}
    stats = VisualStats()
    elements: List[VisualElement] = []
    pictures = scans = 0

    doc = pymupdf.open(str(pdf_path))
    try:
        repeated = _repeated_images(doc)
        seen: set = set()
        for index in range(doc.page_count):
            number = index + 1
            try:
                page_elements = _page_elements(doc[index], number, text_chars.get(number, 0), repeated, seen)
            except Exception as exc:  # noqa: BLE001 - one bad page must not stop the rest
                stats.page_errors += 1
                print(f"    ! page {number}: visual extraction failed ({type(exc).__name__}: {exc})")
                continue
            for element in page_elements:
                if element.kind == KIND_TABLE:
                    stats.tables += 1
                elif element.kind == KIND_PAGE_SCAN:
                    if scans >= config.MAX_SCAN_PAGES_PER_DOC:
                        stats.over_limit += 1
                        continue
                    scans += 1
                    stats.scanned_pages += 1
                else:
                    if pictures >= config.MAX_FIGURES_PER_DOC:
                        stats.over_limit += 1
                        continue
                    pictures += 1
                    if element.kind == KIND_IMAGE:
                        stats.images += 1
                    else:
                        stats.figures += 1
                elements.append(element)
    finally:
        doc.close()

    print(f"[2b] Visuals   : {stats.tables} tables, {stats.images} pictures, {stats.figures} drawn figures, "
          f"{stats.scanned_pages} scanned pages" + (f", {stats.over_limit} over the limit" if stats.over_limit else ""))
    return elements, stats
