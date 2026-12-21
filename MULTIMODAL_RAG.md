# Multimodal RAG — tables, charts, diagrams and scanned pages in Ask

Ask and agents answer from Knowledge documents through the Python RAG service (`rag/`). Until this
change that service read only a PDF's **text layer**: a table came out as loose words, a chart or
diagram was invisible, and a scanned PDF was refused. Now a PDF's tables, charts, graphs, diagrams,
pictures and scanned pages are read too, and an answer can show the picture it came from.

Everything that worked before still works the same way: the same collections, embedding model,
vector size, routes and responses (new fields are only added). `PYRAG_MULTIMODAL=false` turns the
whole upgrade off and gives the old text-only pipeline exactly.

## 1. Audit: what was there and what was reused

| Part | Before | After |
|---|---|---|
| PDF text (`step01`–`step04`) | PyMuPDF + font repair, cleaning, chunking | **Unchanged**, reused as is |
| Embeddings (`step05`) | Gemini or local model, one per service | **Unchanged**: visual content is embedded as text with the same model, so nothing is re-indexed |
| Qdrant (`step06`) | one collection per company + shared library, `__answers` side collection | **Reused**; one more side collection per Knowledge Base, `__assets`, holds pictures |
| Retrieval (`step08`–`step09`) | cosine top-k over the company store + shared library | **Unchanged** |
| Answer (`step10`) | text prompt, `[S1]` citations | Same prompt, plus the pictures behind the best matches; falls back to text if the model refuses images |
| Answer cache | per collection | **Unchanged** |
| HTTP API (`main.py`) | PDF ingest route existed but **nothing called it** | Ingest route gains `replace`/`shared`; new picture route |
| .NET API | sent only plain **text** documents (`PUT …/documents/{id}`) | Also uploads PDFs (`POST /api/rag/ingest-pdf`) and sends them **whole** |
| Knowledge page | "PDF upload isn't supported by this API" | Accepts a PDF |
| Ask page | sources: title + snippet | + kind (Table, Chart, …) and the picture |

Gaps found: the app could not send a PDF to the RAG service at all, and the service could not read
anything but text.

## 2. Design

### Ingest (per PDF)

```
PDF ─ step 2  text layer per page (unchanged)
    ─ step 2b find visual elements, PyMuPDF only, no model:
         table      page.find_tables(); cells read from their boxes → Markdown
         image      raster pictures (photos, pasted charts, screenshots)
         figure     vector drawings (charts/diagrams drawn as paths, e.g. from Excel/Word)
         page_scan  a page with no text layer but a picture on it
       each gets a JPEG crop of its area (page rendered, so labels/axes are included)
       left out: small pictures, pictures repeated on most pages (logos), bordered text boxes
    ─ step 2c vision model (PYRAG_VISION_*) reads every image/figure/scan:
         figure → JSON {category, title, description with every readable value, visible text}
         scan   → full transcription (tables as Markdown, [Figure: …] lines)
         logos/ornaments it recognises are dropped; a failed call loses only that element
    ─ step 3/4 page text + transcribed scans → cleaned, chunked (unchanged code)
    ─ step 4b table chunks (long tables split by rows, header repeated in every piece)
              figure chunks ("Chart on page 2: Monthly defect rate\n…description…")
    ─ step 5/6 every chunk embedded with the same text model into the same collection;
              pictures stored in <collection>__assets
```

Chunk metadata gains `element_type` (`table`, `chart`, `diagram`, `image`, `figure`, `page_scan`;
absent = text, which is how every older chunk reads) and `asset_id`.

**Why descriptions and not a multimodal embedding model.** Embedding images directly (CLIP, ColPali,
a multimodal embedding API) would need a second vector space: new vector sizes, re-indexing every
document, and a model that does not fit the free 512 MB RAG service. A written description embeds
with the model already in use, works in every existing collection, and is also what makes numbers
in a chart searchable ("which month had the most defects?"). The picture itself still reaches the
answering model at question time, so values are read from the chart, not only from its description.

### Answering

Retrieval is unchanged. For the best-ranked chunks that have a picture (charts, diagrams, pictures,
scans; not tables, whose cells are already exact text), up to `PYRAG_MAX_ANSWER_IMAGES` pictures are
attached to the prompt, each labelled with its `[S#]` marker. The context header names the element
type (`[S2] (qc.pdf, page 4, chart)`). If the answering model refuses images, the same question is
asked again with text only. With no pictures it is the same single text call as before; the system
prompt only gained a short paragraph on how to use table/figure passages.

Each source in the answer carries `element_type`, `asset_id` and the `collection` it came from.

### In the app

```
Knowledge page ─POST /api/rag/ingest-pdf (multipart, knowledge.manage)─▶ API
   validates (%PDF-, size, fields), reads the text layer with PdfPig → document body
   keeps the original: Supabase bucket "knowledge-files" (or App_Data/knowledge-files)
   manual_documents row: FileName, FileKey, FileBytes                      AskStatus = pending
KnowledgeAskSyncWorker ─POST /api/kb/{store}/ingest?replace=true─▶ RAG service (the PDF itself)
   stores what was read: AskChunks, AskTables, AskFigures, AskScannedPages; retries on failure
Ask ─POST /api/ask─▶ API ─query─▶ RAG service
   citation: kind + imageUrl = /api/ask/images/{shared | company id}/{asset id}
Ask page ─GET imageUrl (bearer token)─▶ API checks the caller reaches that company
   (the shared library: anyone who may ask) ─▶ RAG service GET /api/kb/{c}/assets/{id}
```

* A company's pictures live only in that company's `__assets` collection, and the picture route
  only serves a picture from the collection named in the path. Another company's store answers
  404, never 403, so its existence isn't confirmed.
* Text documents are sent exactly as before (`PUT …/documents/{id}`).
* `replace=true` reads the new copy (text, tables, vision calls) before removing the old one, so a
  PDF that can't be read leaves the earlier copy searchable.

## 3. Configuration

RAG service (`rag/config.py`, repo-root `.env`):

| Key | Default | Meaning |
|---|---|---|
| `PYRAG_MULTIMODAL` | `true` | `false` = text-only pipeline, exactly as before |
| `PYRAG_VISION_PROVIDER` / `PYRAG_VISION_MODEL` | the answering model | Model that reads figures and scans (`google` or `openai`) |
| `PYRAG_MAX_FIGURES_PER_DOC` | 60 | Pictures/figures sent to the vision model per PDF; the rest are counted as skipped |
| `PYRAG_MAX_SCAN_PAGES_PER_DOC` | 40 | Scanned pages transcribed per PDF |
| `PYRAG_VISION_CONCURRENCY` | 4 | Parallel vision calls (2 on the free Render plan) |
| `PYRAG_MIN_FIGURE_AREA` | 0.02 | Smaller share of the page = icon, ignored |
| `PYRAG_ASSET_MAX_SIDE` / `PYRAG_ASSET_JPEG_QUALITY` | 1280 / 80 | Stored picture size |
| `PYRAG_ANSWER_IMAGES` / `PYRAG_MAX_ANSWER_IMAGES` | `true` / 3 | Pictures attached when answering |

API: `KNOWLEDGE_MAX_PDF_MB` (50, keep ≤ `PYRAG_MAX_UPLOAD_MB`), `KNOWLEDGE_FILE_BUCKET`
(`knowledge-files`), `KNOWLEDGE_FILE_STORAGE_PATH`, `PYRAG_INGEST_TIMEOUT_SECONDS` (600).

`GET /health` on the RAG service reports `multimodal`, `vision_ready` and `vision_model`.

## 4. Cost and limits

* Tables cost nothing. Each picture, drawn figure or scanned page is one vision call when the PDF is
  added (with `gpt-5.4-mini`, about the cost of one Camera AI frame), capped per PDF as above.
* Answers with pictures send up to 3 images more per question; cached answers send none.
* Vector charts are found by clustering drawing paths. A chart made of very few paths (fewer than 8)
  is not found as a figure; its text labels still reach the page text.
* Table detection finds ruled tables. A table laid out with spaces only stays in the page text.
* The vision model can misread small print. It is told never to guess values, and the answer model
  sees the picture itself for the top matches.
* Documents indexed before this change keep working as text. Re-upload a PDF to have its visuals read.

## 5. Tests

* `rag/tests/test_multimodal.py` (18): builds a PDF with a ruled table, a vector bar chart, a photo, a
  scanned page, a repeated logo and a bordered text box. It checks what is found and what is left
  out, table Markdown, vision failures, chunking, `PYRAG_MULTIMODAL=false` = old chunks exactly,
  ingest + answer on an in-memory Qdrant with pictures attached, the text fallback, picture
  storage/cleanup, and the routes (auth, ids, `__assets` names refused). The 52 earlier tests pass
  unchanged.
* `MultimodalRagUnitTests` (.NET): picture links and store mapping, the old text citation unchanged,
  the PDF/picture wire format, the knowledge file store.
* `DbKnowledgeCompanyStoresTests` (Docker): upload → sync (the PDF itself, the right store,
  `replace=true`) → Ask citation with a picture → only that company can open it; scanned PDFs
  accepted; non-PDFs and users without `knowledge.manage` refused.
