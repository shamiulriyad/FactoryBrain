"""STEP 2c - Read visual elements with a vision model.

Search works on text, so each picture, chart and diagram found in step 2b is
turned into a detailed written description (values, axes, labels, steps of a
flow) by a vision-capable chat model - Gemini or OpenAI, PYRAG_VISION_PROVIDER /
PYRAG_VISION_MODEL. That description is embedded with the same text embedding
model as every other chunk, so the collection, its vector size and retrieval stay
exactly as they were. Scanned pages are transcribed the same way (OCR by the
vision model), so a scanned PDF becomes searchable instead of being refused.

Tables need no model: step 2b already read their cells.

A failed call only loses that one element (counted, logged); ingestion goes on.
"""

from __future__ import annotations

import base64
import json
import re
from concurrent.futures import ThreadPoolExecutor
from typing import List, Optional, Tuple

from langchain_core.messages import HumanMessage

import config
from rag.step02b_extract_visuals import KIND_PAGE_SCAN, KIND_TABLE, VisualElement

# What the model may call a picture; the first group is dropped (not worth indexing).
SKIP_CATEGORIES = {"logo", "decoration", "icon", "blank"}
# A box of plain text drawn with lines is already in the page's text layer.
SKIP_FOR_DRAWINGS = {"text"}

FIGURE_PROMPT = """You are indexing one element of a PDF page so that people can later find it by searching and \
get correct answers about it. The document is "{file}", page {page}.
Text printed in and around the element (labels, caption) - may be empty or partly unrelated:
\"\"\"{nearby}\"\"\"

Look at the image and reply with ONLY a JSON object, no other text:
{{"category": one of "chart", "graph", "diagram", "flowchart", "table", "photo", "drawing", "map", "screenshot", \
"logo", "decoration", "text",
 "title": "a short title; use the caption if there is one",
 "description": "a complete description in English. Charts and graphs: the chart type, what each axis measures and \
its units, every series, the values you can read (with their labels), the trend, the highest and lowest points. \
Diagrams and flowcharts: every component or step and how they connect, in order. Tables: every row. Photos and \
drawings: what is shown, with any details relevant to garment manufacturing (machines, parts, fabric, defects, \
measurements, safety signs).",
 "text": "every piece of text visible in the image, verbatim, in its original language"}}
Never invent values you cannot read; say they are unreadable."""

SCAN_PROMPT = """This is page {page} of the scanned document "{file}". Transcribe ALL of its text faithfully, \
in reading order and in its original language. Write tables as Markdown tables. For each chart, diagram or \
photo on the page, add a line "[Figure: ...]" describing it in detail, with every value you can read; \
leave out logos, icons and decorations. Reply with the transcription only. If the page is blank, reply with an empty string."""


def get_vision_llm():
    """The vision chat model, or None when it cannot be used (multimodal off, no key)."""
    if not config.MULTIMODAL:
        return None
    problem = config.vision_api_key_problem()
    if problem:
        print(f"[2c] Vision    : off - {problem}. Figures and scanned pages will not be read.")
        return None
    try:
        if config.VISION_PROVIDER == "openai":
            from langchain_openai import ChatOpenAI

            llm = ChatOpenAI(model=config.VISION_MODEL, api_key=config.OPENAI_API_KEY,
                             base_url=config.OPENAI_BASE_URL, timeout=120, max_retries=2)
        else:
            from langchain_google_genai import ChatGoogleGenerativeAI

            llm = ChatGoogleGenerativeAI(model=config.VISION_MODEL, google_api_key=config.GOOGLE_API_KEY,
                                         temperature=0.0, timeout=120, max_retries=2)
    except Exception as exc:  # noqa: BLE001 - reported, the text pipeline still works
        print(f"[2c] Vision    : off - could not build {config.VISION_PROVIDER}/{config.VISION_MODEL}: {exc}")
        return None
    print(f"[2c] Vision    : {config.VISION_PROVIDER}/{config.VISION_MODEL}")
    return llm


def image_part(jpeg: bytes) -> dict:
    """A LangChain content part carrying a JPEG; both ChatOpenAI and Gemini accept it."""
    return {"type": "image_url", "image_url": {"url": "data:image/jpeg;base64," + base64.b64encode(jpeg).decode()}}


def _text_of(reply) -> str:
    content = getattr(reply, "content", reply)
    if isinstance(content, list):  # some providers return content parts
        content = "".join(p.get("text", "") if isinstance(p, dict) else str(p) for p in content)
    return str(content or "").strip()


_FENCE = re.compile(r"^```(?:json)?\s*|\s*```$", re.IGNORECASE)


def parse_description(raw: str) -> dict:
    """The model's JSON reply as a dict with category/title/description/text.
    A reply that is not JSON is kept whole as the description."""
    text = _FENCE.sub("", raw.strip()).strip()
    data = None
    try:
        data = json.loads(text)
    except ValueError:
        start, end = text.find("{"), text.rfind("}")
        if 0 <= start < end:
            try:
                data = json.loads(text[start:end + 1])
            except ValueError:
                data = None
    if not isinstance(data, dict):
        return {"category": "", "title": "", "description": text, "text": ""}

    def field(name: str) -> str:
        value = data.get(name, "")
        if isinstance(value, (list, dict)):
            value = json.dumps(value, ensure_ascii=False)
        return str(value or "").strip()

    return {"category": field("category").lower(), "title": field("title"),
            "description": field("description"), "text": field("text")}


def _describe_one(llm, element: VisualElement, filename: str) -> None:
    if element.kind == KIND_PAGE_SCAN:
        prompt = SCAN_PROMPT.format(page=element.page_number, file=filename)
        reply = llm.invoke([HumanMessage(content=[{"type": "text", "text": prompt}, image_part(element.image)])])
        element.description = _text_of(reply)
        element.category = "page"
        element.skipped = not element.description
        return

    prompt = FIGURE_PROMPT.format(file=filename, page=element.page_number,
                                  nearby=element.nearby_text.replace('"""', "'''") or "(none)")
    reply = llm.invoke([HumanMessage(content=[{"type": "text", "text": prompt}, image_part(element.image)])])
    parsed = parse_description(_text_of(reply))
    element.category = parsed["category"]
    element.title = parsed["title"][:200]
    element.description = parsed["description"]
    element.visible_text = parsed["text"]
    drop = element.category in SKIP_CATEGORIES or (element.kind != "image" and element.category in SKIP_FOR_DRAWINGS)
    element.skipped = drop or not (element.description or element.visible_text)


def describe_elements(elements: List[VisualElement], llm, filename: str) -> Tuple[int, int]:
    """Fill in description/category/title for every element that needs the vision model.

    Returns (described, failed). Without a model every picture/figure/scan is marked
    skipped (tables are kept: their cells were already read)."""
    todo = [e for e in elements if e.kind != KIND_TABLE and e.image]
    if not todo:
        return 0, 0
    if llm is None:
        for element in todo:
            element.skipped = True
        return 0, 0

    failed = 0

    def run(element: VisualElement) -> Optional[str]:
        try:
            _describe_one(llm, element, filename)
            return None
        except Exception as exc:  # noqa: BLE001 - one element, not the document
            element.skipped = True
            return f"page {element.page_number} {element.kind}: {type(exc).__name__}"

    with ThreadPoolExecutor(max_workers=config.VISION_CONCURRENCY) as pool:
        for problem in pool.map(run, todo):
            if problem:
                failed += 1
                print(f"    ! vision model failed on {problem}")

    described = sum(1 for e in todo if not e.skipped)
    dropped = len(todo) - described - failed
    print(f"[2c] Described : {described} of {len(todo)} pictures/figures/scans"
          + (f", {dropped} logos/ornaments left out" if dropped else "")
          + (f", {failed} failed" if failed else ""))
    return described, failed
