"""Multimodal PDFs: tables, charts, pictures and scanned pages, end to end.

No network: the PDF is built here with PyMuPDF, Qdrant runs in memory, and the
embedder, vision model and answering model are stand-ins.

    pytest tests/test_multimodal.py
"""

import json
import sys
import threading
from pathlib import Path

import pymupdf
import pytest
from fastapi.testclient import TestClient
from langchain_core.documents import Document
from langchain_core.embeddings import DeterministicFakeEmbedding
from langchain_core.messages import AIMessage
from langchain_core.runnables import RunnableLambda
from qdrant_client import QdrantClient

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

import config  # noqa: E402
import main  # noqa: E402
from api import chat, ingest  # noqa: E402
from rag import answer_cache, asset_store, index_meta  # noqa: E402
from rag import step06_vector_store  # noqa: E402
from rag.multimodal import build_pdf_chunks  # noqa: E402
from rag.step02_extract_text import extract_text  # noqa: E402
from rag.step02b_extract_visuals import extract_visual_elements, table_markdown  # noqa: E402
from rag.step02c_describe_visuals import describe_elements, parse_description  # noqa: E402
from rag.step03_clean_text import clean_documents  # noqa: E402
from rag.step04_chunking import chunk_documents  # noqa: E402
from rag.step04b_visual_chunks import visual_chunks  # noqa: E402
from rag.step10_generate import format_context, generate_answer  # noqa: E402

KEY = "test-key-0123456789"
HEADERS = {"X-Rag-Api-Key": KEY}
PROSE = ("Needles must be checked at the start of every shift. A broken needle is reported to the line "
         "supervisor at once and every fragment is found before work continues. ") * 3


# --------------------------------------------------------------------------- a test PDF

def _solid(width, height, rgb):
    pix = pymupdf.Pixmap(pymupdf.csRGB, pymupdf.IRect(0, 0, width, height), 0)
    pix.clear_with(0)
    for x in range(0, width, 4):          # a pattern, so it is a real picture
        for y in range(0, height, 4):
            pix.set_pixel(x, y, rgb)
    return pix


def make_pdf(path: Path) -> Path:
    doc = pymupdf.open()
    logo = _solid(40, 40, (200, 20, 20))

    # p1: prose, a bordered text box (not a figure) and a ruled table
    p = doc.new_page()
    p.insert_textbox(pymupdf.Rect(72, 60, 520, 200), PROSE, fontsize=10)
    p.draw_rect(pymupdf.Rect(70, 210, 400, 250))
    p.insert_text((80, 235), "Note: keep the needle log up to date.", fontsize=10)
    rows = [["Defect", "Points", "Size"], ["Hole", "4", "over 3 in"], ["Stain", "2", "up to 1 in"],
            ["Broken stitch", "1", "any"], ["Shading", "3", "visible"]]
    top = 300
    for i in range(len(rows) + 1):
        p.draw_line((72, top + i * 20), (372, top + i * 20))
    for j in range(4):
        p.draw_line((72 + j * 100, top), (72 + j * 100, top + 20 * len(rows)))
    for i, row in enumerate(rows):
        for j, cell in enumerate(row):
            p.insert_text((78 + j * 100, top + 14 + i * 20), cell, fontsize=9)
    p.insert_text((72, top - 10), "Table 1: Defect points", fontsize=10)

    # p2: prose and a vector bar chart
    p = doc.new_page()
    p.insert_textbox(pymupdf.Rect(72, 60, 520, 200), PROSE, fontsize=10)
    x0, y0 = 100, 520
    p.draw_line((x0, y0), (x0 + 320, y0))
    p.draw_line((x0, y0), (x0, y0 - 220))
    for k, h in enumerate([60, 120, 90, 180, 40]):
        p.draw_rect(pymupdf.Rect(x0 + 20 + k * 60, y0 - h, x0 + 60 + k * 60, y0), fill=(0.2, 0.4, 0.8))
        p.insert_text((x0 + 25 + k * 60, y0 + 14), f"M{k + 1}", fontsize=8)
    for g in range(1, 5):
        p.draw_line((x0, y0 - g * 50), (x0 + 320, y0 - g * 50), color=(0.8, 0.8, 0.8))
    p.insert_text((x0, y0 + 40), "Figure 1: Monthly defect rate", fontsize=10)

    # p3: prose and a photo
    p = doc.new_page()
    p.insert_textbox(pymupdf.Rect(72, 60, 520, 200), PROSE, fontsize=10)
    p.insert_image(pymupdf.Rect(100, 260, 400, 480), pixmap=_solid(300, 220, (30, 160, 60)))
    p.insert_text((100, 500), "Photo 1: needle guard fitted on the machine", fontsize=10)

    # p4: a scanned page - one full-page picture of text, no text layer
    scan_src = pymupdf.open()
    sp = scan_src.new_page()
    sp.insert_textbox(pymupdf.Rect(72, 72, 520, 400), "Scanned SOP. Change the needle every 8 hours.", fontsize=14)
    page_pix = sp.get_pixmap(dpi=60)
    p = doc.new_page()
    p.insert_image(p.rect, pixmap=page_pix)

    for page in doc:                      # a small logo on every page: never a figure
        page.insert_image(pymupdf.Rect(540, 20, 570, 50), pixmap=logo)
    doc.save(str(path))
    doc.close()
    return path


@pytest.fixture()
def pdf(tmp_path):
    return make_pdf(tmp_path / "manual.pdf")


class FakeVision:
    """Answers like a vision model would, from the prompt text; thread-safe."""

    def __init__(self, fail_on=None):
        self.calls = []
        self.fail_on = fail_on
        self._lock = threading.Lock()

    def invoke(self, messages):
        parts = messages[-1].content
        prompt = parts[0]["text"]
        assert parts[1]["type"] == "image_url" and parts[1]["image_url"]["url"].startswith("data:image/jpeg;base64,")
        with self._lock:
            self.calls.append(prompt)
        if self.fail_on and self.fail_on in prompt:
            raise RuntimeError("vision quota")
        if "scanned document" in prompt:
            return AIMessage(content="Scanned SOP. Change the needle every 8 hours, and log it.")
        if "Figure 1" in prompt:
            return AIMessage(content="```json\n" + json.dumps({
                "category": "chart", "title": "Monthly defect rate",
                "description": "Bar chart of defects per month: M1 60, M2 120, M3 90, M4 180 (highest), M5 40.",
                "text": "M1 M2 M3 M4 M5"}) + "\n```")
        if "Photo 1" in prompt:
            return AIMessage(content=json.dumps({
                "category": "photo", "title": "Needle guard", "description": "A needle guard fitted on a machine.",
                "text": ""}))
        return AIMessage(content=json.dumps({"category": "logo", "title": "", "description": "a logo", "text": ""}))


# --------------------------------------------------------------------------- step 2b

def test_extraction_finds_the_table_chart_photo_and_scan_but_not_logos_or_boxes(pdf):
    pages = extract_text(pdf)
    elements, stats = extract_visual_elements(pdf, pages)

    kinds = sorted((e.page_number, e.kind) for e in elements)
    assert kinds == [(1, "table"), (2, "figure"), (3, "image"), (4, "page_scan")]
    assert (stats.tables, stats.figures, stats.images, stats.scanned_pages) == (1, 1, 1, 1)

    table = next(e for e in elements if e.kind == "table")
    assert table.markdown.splitlines()[0] == "| Defect | Points | Size |"
    assert "| Hole | 4 | over 3 in |" in table.markdown
    assert table.title == "Table 1: Defect points"           # the caption above it
    for element in elements:
        assert element.image[:3] == b"\xff\xd8\xff" and element.width > 0 and element.height > 0
        assert max(element.width, element.height) <= config.ASSET_MAX_SIDE
    chart = next(e for e in elements if e.kind == "figure")
    assert "Figure 1" in chart.nearby_text


def test_figure_limit_is_counted_not_silently_dropped(pdf, monkeypatch):
    monkeypatch.setattr(config, "MAX_FIGURES_PER_DOC", 1)
    monkeypatch.setattr(config, "MAX_SCAN_PAGES_PER_DOC", 0)
    elements, stats = extract_visual_elements(pdf, extract_text(pdf))
    assert sorted(e.kind for e in elements) == ["figure", "table"]
    assert stats.over_limit == 2


def test_table_markdown_drops_empty_columns_and_needs_two_by_two():
    rows = [["Defect", "", "Points", None], ["Hole", "", "4", None], ["Stain", "", "2|3", None]]
    assert table_markdown(rows) == "| Defect | Points |\n|---|---|\n| Hole | 4 |\n| Stain | 2/3 |"
    assert table_markdown([["only one row", "x"]]) == ""
    assert table_markdown([["a"], ["b"]]) == ""


# --------------------------------------------------------------------------- step 2c

def test_parse_description_reads_fenced_json_and_keeps_plain_text():
    fenced = '```json\n{"category": "Chart", "title": "T", "description": "D", "text": ["a", "b"]}\n```'
    assert parse_description(fenced) == {"category": "chart", "title": "T", "description": "D", "text": '["a", "b"]'}
    assert parse_description("Sure! {\"category\": \"photo\", \"description\": \"x\"} hope it helps")["category"] == "photo"
    assert parse_description("just words") == {"category": "", "title": "", "description": "just words", "text": ""}


def test_describe_elements_keeps_going_when_one_call_fails(pdf):
    elements, _ = extract_visual_elements(pdf, extract_text(pdf))
    vision = FakeVision(fail_on="Photo 1")
    described, failed = describe_elements(elements, vision, "manual.pdf")
    assert (described, failed) == (2, 1)                   # chart + scan read, photo failed
    by_kind = {e.kind: e for e in elements}
    assert by_kind["figure"].category == "chart" and "M4 180" in by_kind["figure"].description
    assert by_kind["image"].skipped
    assert "8 hours" in by_kind["page_scan"].description
    assert not by_kind["table"].skipped                      # tables never need the model
    assert len(vision.calls) == 3


def test_without_a_vision_model_figures_are_skipped_and_tables_kept(pdf):
    built = build_pdf_chunks(pdf, extract_text(pdf), filename="manual.pdf", chunk_size=1000, chunk_overlap=150,
                             vision_llm=None)
    kinds = {c.metadata.get("element_type", "text") for c in built.chunks}
    assert kinds == {"text", "table"}
    assert (built.tables, built.figures, built.scanned_pages, built.visuals_skipped) == (1, 0, 0, 3)


# --------------------------------------------------------------------------- steps 3-4b together

def test_build_pdf_chunks_indexes_text_tables_figures_and_scans(pdf):
    built = build_pdf_chunks(pdf, extract_text(pdf), filename="manual.pdf", chunk_size=1000, chunk_overlap=150,
                             vision_llm=FakeVision())
    by_type = {}
    for chunk in built.chunks:
        by_type.setdefault(chunk.metadata.get("element_type", "text"), []).append(chunk)

    assert set(by_type) == {"text", "table", "chart", "image", "page_scan"}
    assert [c.metadata["chunk_id"] for c in built.chunks] == list(range(len(built.chunks)))
    chart = by_type["chart"][0]
    assert chart.page_content.startswith("Chart on page 2: Monthly defect rate") and "M4 180" in chart.page_content
    assert chart.metadata["page_number"] == 2 and chart.metadata["source_file"] == "manual.pdf"
    assert by_type["table"][0].page_content.startswith("Table 1: Defect points (page 1)\n| Defect | Points | Size |")
    assert "8 hours" in by_type["page_scan"][0].page_content and by_type["page_scan"][0].metadata["page_number"] == 4

    asset_ids = {a[0] for a in built.assets}
    chunk_assets = {c.metadata["asset_id"] for c in built.chunks if "asset_id" in c.metadata}
    assert chunk_assets == asset_ids and len(asset_ids) == 4  # table, chart, photo, scan
    assert built.counts() == {"pages": 4, "tables": 1, "figures": 2, "scanned_pages": 1, "visuals_skipped": 0}


def test_multimodal_off_is_exactly_the_text_pipeline(pdf, monkeypatch):
    monkeypatch.setattr(config, "MULTIMODAL", False)
    vision = FakeVision()
    built = build_pdf_chunks(pdf, extract_text(pdf), filename="manual.pdf", chunk_size=1000, chunk_overlap=150,
                             vision_llm=vision)
    old = chunk_documents(clean_documents(extract_text(pdf)), 1000, 150)
    assert [c.page_content for c in built.chunks] == [c.page_content for c in old]
    assert not built.assets and vision.calls == []
    assert all("element_type" not in c.metadata for c in built.chunks)


def test_a_long_table_is_split_by_rows_with_the_header_in_every_piece():
    from rag.step02b_extract_visuals import VisualElement

    rows = "\n".join(f"| Style {i} | {i * 10} pcs |" for i in range(80))
    element = VisualElement("table", 5, (0, 0, 1, 1), markdown="| Style | Qty |\n|---|---|\n" + rows,
                            title="Line plan")
    chunks = visual_chunks([element], chunk_size=400, chunk_overlap=50)
    assert len(chunks) > 3
    for i, chunk in enumerate(chunks, start=1):
        lines = chunk.page_content.splitlines()
        assert lines[0] == f"Table on page 5: Line plan (part {i} of {len(chunks)})"
        assert lines[1:3] == ["| Style | Qty |", "|---|---|"]
    body = [ln for c in chunks for ln in c.page_content.splitlines()[3:]]
    assert body == rows.splitlines()                        # every row once, in order


# --------------------------------------------------------------------------- ingest + answer, in-memory Qdrant

@pytest.fixture()
def memory_qdrant(monkeypatch, tmp_path):
    client = QdrantClient(":memory:")
    monkeypatch.setattr(step06_vector_store, "get_client", lambda: client)
    monkeypatch.setattr(config, "QDRANT_PATH", None)
    monkeypatch.setattr(config, "EMBED_SLEEP", 0)
    monkeypatch.setattr(index_meta, "META_DIR", tmp_path / "meta")
    return client


class RecordingLlm:
    def __init__(self, reject_images=False):
        self.inputs = []
        self.reject_images = reject_images

    def runnable(self):
        def respond(value):
            messages = value.to_messages() if hasattr(value, "to_messages") else value
            has_image = any(isinstance(m.content, list) and any(p.get("type") == "image_url" for p in m.content)
                            for m in messages)
            self.inputs.append((messages, has_image))
            if has_image and self.reject_images:
                raise ValueError("this model does not accept images")
            return AIMessage(content="M4 had the most defects, 180 [S1].")
        return RunnableLambda(respond)


def test_ingest_then_answer_uses_the_chart_picture(pdf, memory_qdrant, monkeypatch):
    embeddings = DeterministicFakeEmbedding(size=16)
    result = ingest.ingest_document(collection_name="kb_a", document_id="doc-1", pdf_path=pdf, filename="manual.pdf",
                                    chunk_size=1000, chunk_overlap=150, embeddings=embeddings,
                                    vision_llm=FakeVision())
    assert result["tables"] == 1 and result["figures"] == 2 and result["scanned_pages"] == 1
    first_count = memory_qdrant.count("kb_a").count
    assert memory_qdrant.count("kb_a__assets").count == 4

    # Sending it again with replace never duplicates chunks or pictures.
    ingest.ingest_document(collection_name="kb_a", document_id="doc-1", pdf_path=pdf, filename="manual.pdf",
                           chunk_size=1000, chunk_overlap=150, embeddings=embeddings, vision_llm=FakeVision(),
                           replace=True)
    assert memory_qdrant.count("kb_a").count == first_count
    assert memory_qdrant.count("kb_a__assets").count == 4

    llm = RecordingLlm()
    out = chat.answer_question(collection_name="kb_a", question="Which month had the most defects?",
                               top_k=first_count, similarity_threshold=None, embeddings=embeddings,
                               llm=llm.runnable(), use_cache=False)
    messages, has_image = llm.inputs[-1]
    assert has_image
    images = [p for p in messages[-1].content if p.get("type") == "image_url"]
    assert 1 <= len(images) <= config.MAX_ANSWER_IMAGES
    labels = [p["text"] for p in messages[-1].content if p.get("type") == "text"][1:]
    assert all(label.startswith("Picture for [S") for label in labels)
    assert out["answer"] == "M4 had the most defects, 180."
    source = out["sources"][0]
    assert set(source) >= {"element_type", "asset_id", "collection"} and source["collection"] == "kb_a"
    assert source["element_type"] == "text" or source["asset_id"]


def test_answer_falls_back_to_text_when_the_model_refuses_pictures(pdf, memory_qdrant):
    embeddings = DeterministicFakeEmbedding(size=16)
    ingest.ingest_document(collection_name="kb_b", document_id="doc-1", pdf_path=pdf, filename="manual.pdf",
                           chunk_size=1000, chunk_overlap=150, embeddings=embeddings, vision_llm=FakeVision())
    llm = RecordingLlm(reject_images=True)
    out = chat.answer_question(collection_name="kb_b", question="chart?", top_k=50, similarity_threshold=None,
                               embeddings=embeddings, llm=llm.runnable(), use_cache=False)
    assert [has for _, has in llm.inputs] == [True, False]   # tried with pictures, then text only
    assert out["answer"].startswith("M4")


def test_asset_store_round_trip_and_cleanup(memory_qdrant):
    jpeg = b"\xff\xd8\xff" + b"x" * 100
    asset_store.put_many("kb_c", "doc-1", [("a" * 32, jpeg, {"page_number": 1}), ("b" * 32, jpeg, {})])
    asset_store.put_many("kb_c", "doc-2", [("c" * 32, jpeg, {})])
    assert asset_store.get("kb_c", "a" * 32) == (jpeg, "image/jpeg")
    assert asset_store.get("kb_other", "a" * 32) is None     # only its own Knowledge Base serves it
    assert asset_store.get("kb_c", "../etc") is None

    memory_qdrant.create_collection("kb_c", vectors_config=step06_vector_store.VectorParams(
        size=4, distance=step06_vector_store.Distance.COSINE))
    step06_vector_store.delete_document("kb_c", "doc-1")
    assert asset_store.get("kb_c", "a" * 32) is None and asset_store.get("kb_c", "c" * 32) == (jpeg, "image/jpeg")
    step06_vector_store.delete_collection("kb_c")
    assert not memory_qdrant.collection_exists("kb_c__assets")


def test_old_text_chunks_still_answer_without_pictures():
    """Chunks stored before this upgrade carry no element_type/asset_id."""
    old = [(Document(page_content="Change needles every 8 hours.", metadata={"page_number": 3, "source_file": "a.pdf"}), 0.9)]
    assert chat.answer_images(old) == []
    assert format_context(old) == "[S1] (a.pdf, page 3)\nChange needles every 8 hours."
    new = [(Document(page_content="Chart on page 2", metadata={"page_number": 2, "source_file": "a.pdf",
                                                              "element_type": "chart"}), 0.9)]
    assert format_context(new).startswith("[S1] (a.pdf, page 2, chart)")


def test_generate_answer_without_pictures_is_unchanged():
    llm = RecordingLlm()
    generate_answer("hi", [], llm=llm.runnable())
    messages, has_image = llm.inputs[0]
    assert not has_image and len(messages) == 2


# --------------------------------------------------------------------------- HTTP routes

@pytest.fixture()
def client(monkeypatch):
    monkeypatch.setattr(config, "RAG_API_KEY", KEY)
    monkeypatch.setattr(config, "QDRANT_PATH", None)
    return TestClient(main.app)


def test_asset_route_needs_the_key_and_a_valid_id(client, monkeypatch):
    monkeypatch.setattr(asset_store, "get", lambda c, a: (b"jpeg", "image/jpeg") if c == "kb_x" else None)
    assert client.get(f"/api/kb/kb_x/assets/{'a' * 32}").status_code == 401
    assert client.get("/api/kb/kb_x/assets/nothex", headers=HEADERS).status_code == 400
    assert client.get(f"/api/kb/kb_x__assets/assets/{'a' * 32}", headers=HEADERS).status_code == 400
    assert client.get(f"/api/kb/kb_y/assets/{'a' * 32}", headers=HEADERS).status_code == 404
    r = client.get(f"/api/kb/kb_x/assets/{'a' * 32}", headers=HEADERS)
    assert r.status_code == 200 and r.content == b"jpeg" and r.headers["content-type"] == "image/jpeg"


def test_assets_collection_cannot_be_used_as_a_knowledge_base(client):
    r = client.put("/api/kb/kb_x__assets/documents/doc-1", json={"text": "hello"}, headers=HEADERS)
    assert r.status_code == 400


def test_pdf_ingest_route_passes_replace_and_clears_every_cache_for_the_shared_library(client, monkeypatch, pdf):
    calls, cleared = [], []
    monkeypatch.setattr(main, "_ensure_ready", lambda: None)
    monkeypatch.setitem(main._state, "embeddings", object())
    monkeypatch.setitem(main._state, "vision", "vision-model")
    monkeypatch.setattr(main, "ingest_document", lambda **kw: calls.append(kw) or {
        "pages": 4, "chunks": 9, "tables": 1, "figures": 2, "scanned_pages": 1, "visuals_skipped": 0})
    monkeypatch.setattr(answer_cache, "clear_all", lambda: cleared.append(True))

    body = pdf.read_bytes()
    r = client.post("/api/kb/pdf_rag/ingest?document_id=doc-1&filename=manual.pdf&replace=true&shared=true",
                    content=body, headers=HEADERS)
    assert r.status_code == 200, r.text
    assert r.json() == {"pages": 4, "chunks": 9, "tables": 1, "figures": 2, "scanned_pages": 1, "visuals_skipped": 0}
    assert calls[0]["replace"] is True and calls[0]["vision_llm"] == "vision-model"
    assert cleared == [True]

    r = client.post("/api/kb/pdf_rag/ingest?document_id=bad%20id&filename=manual.pdf", content=body, headers=HEADERS)
    assert r.status_code == 400


def test_health_reports_multimodal(client):
    body = client.get("/health").json()
    assert body["multimodal"] is config.MULTIMODAL and "vision_ready" in body
