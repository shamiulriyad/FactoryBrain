<div align="center">

# 🧵 BunonBrain

**AI operations platform for Bangladeshi garment (RMG) factories**

Live line throughput · machine health and energy · QC defects · floor alerts ·
AI agents over a factory knowledge graph. Branded **BunonBrain** in the UI, in
English.

![Next.js](https://img.shields.io/badge/Next.js-15-000000?logo=nextdotjs&logoColor=white)
![React](https://img.shields.io/badge/React-18-61DAFB?logo=react&logoColor=black)
![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-pgvector-4169E1?logo=postgresql&logoColor=white)
![Python](https://img.shields.io/badge/Python-3.11-3776AB?logo=python&logoColor=white)
![License](https://img.shields.io/badge/license-MIT-green)

[Features](#-features) ·
[Architecture](#-architecture) ·
[Quick start](#-quick-start) ·
[Configuration](#-configuration) ·
[API](#-api-overview) ·
[Live deployment](#-live-deployment) ·
[Project structure](#-project-structure)

</div>

---

## ✨ Features

| | Feature | What it does |
|---|---|---|
| 📊 | **Overview** | Morning brief, line board (throughput and bottlenecks), QC summary, live sensor readings |
| 💬 | **Ask BunonBrain** | Answers questions from manuals and policies with hybrid RAG (vector + BM25) and cites its sources |
| 🤖 | **Agents** | Agent runs with a risk tier, and an approval queue for risky actions |
| 🏭 | **Production planning** | Orders, approval-gated production plans, recorded / imported output, planned vs actual, line efficiency from SMV, WIP, delivery risk, time-study bottlenecks and line-balancing proposals, all from the plant's own records |
| 🧾 | **Merchandising** | Buyer orders and milestones; upload POs, tech packs and spec sheets (PDF, DOCX, CSV, text) in versions; values extracted with their quoted source and checked; merchandisers correct and confirm them; conflicts between documents flagged and resolved; deadlines and missing information from the stored records |
| 🔍 | **Quality inspection** | Upload garment photos, AI defect detection with boxes (configurable vision provider), inspector review and corrections, inspection history, defect rates and DHU from reviewed records |
| 👷 | **Workforce (demo)** | Worker directory and profiles, manual roll-call attendance, leave and overtime, neutral performance, machine skills and training, grievances and confidential wellbeing on browser-only demo data |
| 🚨 | **Floor alerts** | Alerts stored by the backend and broadcast over SignalR (`/hubs/factory`) |
| 🔐 | **Access control** | Twenty roles, permission-based, scoped to factories and production lines; each factory's data (merchandising, QC, production, styles, approvals, alerts, documents, mail) is kept apart, and a record outside the caller's factories answers 404 ([ACCESS_CONTROL.md](ACCESS_CONTROL.md)) |
| 🧵 | **Workers & workstations** | Worker register, RFID cards, workstation assignments and transfers |
| 🕒 | **Attendance & shifts** | Shifts, attendance, breaks and overtime with approvals |
| 📷 | **Cameras & devices** | Camera registration, coverage, video sources (encrypted credentials), polygon zones; IoT devices with heartbeat health and a device simulator |
| 🖥 | **Central monitoring** | Monitoring room, camera grid, event timeline, alerts (acknowledge / escalate / resolve / dismiss) and a simulator, live over SignalR (`/hubs/monitoring`), scoped per factory and line ([MONITORING_EVENTS.md](MONITORING_EVENTS.md)) |
| 🪪 | **Verified worker identity** | Links a camera track to a worker only when an active RFID card is read at a reader mapped to the worker's assigned workstation and exactly one track is in that workstation's camera zone; ambiguous cases go to a manual review queue with an audit trail. RFID simulator included. Never by face or appearance; raw card UIDs never exposed ([IDENTITY_ASSOCIATION.md](IDENTITY_ASSOCIATION.md)) |
| 📊 | **Factory analytics & reports** | Factory overview, production (line / shift / machine, hourly / daily, planned vs actual), machine uptime and downtime (missing data is never downtime), workforce (attendance, overtime, assignments), AI activity observations (estimates, aggregate only) and rule-based operational insights with evidence; daily / weekly / monthly and topic reports as CSV / PDF, scoped and audited ([ANALYTICS.md](ANALYTICS.md)) |
| 🎯 | **Production planning & targets** | Orders with a lifecycle and history, garment styles and operation sequences, allocation of orders over lines (with a recorded override beyond the order quantity), versioned targets, capacity estimates that say what is missing instead of guessing, daily plans (review, approval, publication, revisions), planned vs actual from the IoT counters (verified output counters only), delay and capacity exceptions with their evidence, and plan-vs-actual reports ([PLANNING.md](PLANNING.md)) |
| 📧 | **Email inbox** | Factory mailboxes read over IMAP (read-only, nothing is sent): mail from buyers, suppliers and banks with its document attachments, the document type each one points to, a draft document from an attachment in one step, an AI reply draft for a person to edit and send from their own mail (facts it lacks left as [needs input]), dismiss; per factory, audited |
| 📄 | **Factory documentation automation** | 71 document types across production, HR, store, quality, merchandising, compliance, commercial, devices, procurement, accounts, maintenance and security: reports generated from records, forms with server-side calculations (AQL, 4-point fabric scoring, costing, wages, totals, stock), uploads read by rules first and the configured AI only for missing fields, AI drafts of free-text fields, versions, approval by type and risk, PDF / Excel / Word downloads, missing-document and overdue notifications, and a store stock ledger. Cross-checks catch errors before they cost money: invoice ↔ packing list ↔ LC (with accepted LC amendments), supplier bill ↔ supplier PO ↔ GRN (three-way match), salary sheet ↔ payroll input, goods at the gate ↔ approved gate pass, suppliers against the approved supplier list. Reminders: licenses and certificates 30 / 15 / 7 days before expiry, preventive maintenance a week before it is due ([DOCUMENTS.md](DOCUMENTS.md)) |
| 🏭 | **Machine monitoring & IoT** | Machine states from sensor telemetry (RUNNING / IDLE / STOPPED / ERROR, OFFLINE or UNKNOWN when sensors can't be trusted, maintenance), production counts from piece counters with configurable counting rules, shifts and audited corrections, machine alerts through the existing alert workflow, device health; MQTT (preferred), HTTP device keys and an IoT simulator through one pipeline. Simulated and real data never mix ([IOT_INTEGRATION.md](IOT_INTEGRATION.md)) |
| 👁 | **Computer vision (Python)** | Separate FastAPI service in [`computer-vision/`](computer-vision/): YOLO person detection + ByteTrack tracking + zone association, plus optional activity recognition (YOLO pose + temporal classification of basic posture / movement: standing, sitting, walking, bending, reaching, or unknown) and a garment-activity pipeline (dataset tools, training, evaluation and live inference of a CNN + GRU model for sewing, cutting, packing…; no model trained yet, accuracy pending), sending REAL events to the monitoring room. No face recognition, no worker identities, no productivity scoring |
| 🎭 | **Demo mode** | With no LLM key, Ask and agent runs return deterministic canned answers |
| 📄 | **PDF RAG (Python)** | Standalone LangChain + Qdrant + Gemini pipeline in [`rag/`](rag/) |

---

## 🏗 Architecture

```mermaid
flowchart LR
    user(["👷 Browser"])

    subgraph FE["Frontend · Next.js 15 · :3000"]
        ui["React pages + Zustand"]
        proxy["/api/* rewrite<br/>+ admin proxy"]
        ui --> proxy
    end

    subgraph BE["Backend · ASP.NET Core 10 · :5000"]
        ctrl["Controllers<br/>auth · validation · rate limit"]
        svc["Services<br/>Ask · RAG · Agents · Sensors · QC"]
        sim["Simulator<br/>hosted service"]
        hub["SignalR hub"]
        ctrl --> svc
        sim --> svc
        svc --> hub
    end

    db[("PostgreSQL<br/>+ pgvector")]
    ai["LLM and embeddings<br/>OpenAI · Anthropic · Gemini"]

    subgraph PY["rag/ · standalone"]
        py["Python PDF RAG"] --> qd[("Qdrant")]
    end

    user --> ui
    proxy --> ctrl
    svc --> db
    svc -.->|"optional"| ai
    py -.-> ai
```

- The browser talks only to Next.js, which rewrites `/api/*` to the .NET backend.
- The backend owns all data and every AI call. With no keys it still runs: demo
  answers and a local hash vectorizer.
- `rag/` is a separate tool. The backend does not call it.

📐 **Full diagrams** (backend layers, Ask request flow, live data, RAG, security):
[ARCHITECTURE.md](ARCHITECTURE.md)

---

## 🚀 Quick start

### Prerequisites

- Node.js 20+
- .NET 10 SDK
- PostgreSQL with the pgvector extension (local, Docker or Supabase)
- Python 3.11 (only for `rag/` and `computer-vision/`)

### 1. Environment

One `.env` at the repo root configures everything (frontend, API and `rag/`):

```bash
cp .env.example .env        # then fill in BUNONBRAIN_DB, keys, etc.
```

### 2. Database

Local Docker (matches the default `BUNONBRAIN_DB`):

```bash
docker run -d --name fb-pg -p 5432:5432 \
  -e POSTGRES_PASSWORD=postgres -e POSTGRES_DB=bunonbrain \
  pgvector/pgvector:pg16
```

Or use **Supabase**: take the *Session pooler* string from Dashboard → Connect
and use the Supabase `BUNONBRAIN_DB` line in `.env`.

### 3. Backend API

```bash
cd BunonBrain.Backend/BunonBrain.Api
dotnet run                  # reads the repo-root .env
```

The API listens on `http://localhost:5000`. On startup it creates the `vector`
extension, applies EF Core migrations and seeds demo data.

- Health check: `GET /health`
- Swagger UI (Development only): `/swagger`

### 4. Frontend

```bash
cd frontend
npm install
npm run dev                 # reads the repo-root .env
```

Open **http://localhost:3000**. Requests to `/api/*` are proxied to the backend
URL in `NEXT_PUBLIC_API_URL` / `DOTNET_API_URL` (default `http://localhost:5000`).

### 5. PDF RAG (optional)

```bash
cd rag
py -3.11 -m venv venv && venv\Scripts\activate      # macOS/Linux: source venv/bin/activate
pip install -r requirements.txt -r requirements-local.txt
# set GOOGLE_API_KEY and the PYRAG_* keys in the repo-root .env
python ingest.py --pdf data/your-file.pdf --recreate
python ask.py "your question"
```

Details: [rag/README.md](rag/README.md)

### 6. Computer vision (optional)

```bash
cd computer-vision
py -3.11 -m venv .venv && .venv\Scripts\activate     # macOS/Linux: source .venv/bin/activate
pip install torch==2.6.0 torchvision==0.21.0 --index-url https://download.pytorch.org/whl/cpu
pip install -r requirements-dev.txt
python scripts/download_model.py                     # YOLO11n weights into models/
copy .env.example .env                               # set CV_API_KEY and CV_BACKEND_SERVICE_KEY
python -m uvicorn app.main:create_app --factory --host 127.0.0.1 --port 8100
```

The backend needs the same key in the repo-root `.env` (`CV_SERVICE_KEY`, at
least 32 characters) and the factories it may serve (`CV_SERVICE_FACTORIES`,
e.g. `MAIN`). Then start a camera with `POST /cameras/{id}/start` (header
`X-API-Key`) and watch its events in **Monitoring room**. Details, webcam / RTSP
setup and the event contract: [computer-vision/README.md](computer-vision/README.md).

---

## ⚙ Configuration

**One file for everything:** `.env` at the repo root (template:
[`.env.example`](.env.example), every option explained there). It is git-ignored.
Never commit real values. Real shell or Docker env vars always win over the file.

| App | How it finds the root `.env` | Main keys |
|---|---|---|
| Next.js | `frontend/next.config.mjs` loads it | `NEXT_PUBLIC_API_URL`, `DOTNET_API_URL` |
| .NET API | `Program.cs` walks up from its working directory | `BUNONBRAIN_DB`, `JWT_SIGNING_KEY`, `SEED_ADMIN_*`, `LLM_*`, `RAG_EMBEDDING_*`, `CORS_ORIGINS`, `SIMULATOR_ENABLED` |
| Python RAG | `rag/config.py` loads `../.env` | `GOOGLE_API_KEY`, `PYRAG_*` |

The Python keys carry a `PYRAG_` prefix so they never clash with the API's
(for example, both have an LLM model setting).

- Every API route except `/health` and `/api/auth/{login,refresh,logout}`
  needs a signed-in user. Create the first **Super Admin** with `SEED_ADMIN_EMAIL` /
  `SEED_ADMIN_PASSWORD`, then sign in at `/login`. Access is role-based with
  factory and production-line scope: twenty system roles (Super Admin, Factory
  Admin, Factory Manager, Production Supervisor, Monitoring Operator, HR /
  Attendance Officer, IT / Device Administrator, Worker, and the documentation
  roles Document Controller, Merchandiser, Store / Inventory Officer, QC / QA
  Officer, Compliance Officer, Commercial / Shipping Officer, and Management
  Viewer, IE / Planning Officer, Procurement / Purchase Officer, Accounts /
  Finance Officer, Maintenance Officer and Security / Gate Officer) grant module
  permissions, and the API checks a permission on every request. See
  [ACCESS_CONTROL.md](ACCESS_CONTROL.md) for the matrix, the rules and the
  user / role / factory APIs. `ADMIN_API_TOKEN` is retired and no longer read.

- `JWT_SIGNING_KEY` (32+ bytes) is required in Production.
- `LLM_PROVIDER` can be `openai`, `gemini` or `anthropic`. An Admin can also
  set the provider, model and key in **Settings → Advanced**; saved settings
  are stored in the database (the key encrypted with
  `AI_SETTINGS_ENCRYPTION_KEY`), survive restarts, take effect from the next
  question, and from then on win over the `LLM_*` variables (which are read
  only at startup). Clearing them really switches Ask to demo mode.
- Embeddings are configured separately (`RAG_EMBEDDING_*`, or Settings →
  Advanced): an LLM key never changes them. With no embedding key, RAG uses a
  local hash vectorizer. Changing the embedding provider or dimensions, or
  reindexing, shows a plan (documents, vector size, cost) and runs only after an
  Admin confirms it; the API never re-embeds on its own at startup.
- Quality inspection: `QC_VISION_PROVIDER` = `llm` (the configured LLM provider's vision model)
  or `http` (your own detection model, contract in ARCHITECTURE.md §9). Unset, inspections
  are stored and marked "AI analysis not configured" and can be reviewed manually; nothing
  is predicted. Images are stored under `QC_IMAGE_STORAGE_PATH` (mount a volume in Docker).
- Production planning: set `PRODUCTION_TIME_ZONE` to the plant's zone (default UTC); lines, shifts and
  styles are added by an Admin on Production → Setup, nothing is seeded. Formulas and the approval
  workflow: ARCHITECTURE.md §10; other `PRODUCTION_*` settings: `.env.example`.
- Merchandising: `MERCH_EXTRACTION_PROVIDER` is `rules` by default (a label / table parser, not AI);
  `llm` uses the language model from Settings → AI; `none` turns extraction off. Originals are stored
  under `MERCH_DOCUMENT_STORAGE_PATH` (mount a volume in Docker). There is no OCR; mail reaches the
  documents through the Email inbox below. Details: ARCHITECTURE.md §11.
- Documents and inbox: `DOCUMENT_AUTOMATION_ENABLED=true` runs the document automation every 30
  minutes (scheduled report drafts, missing and overdue notifications, license and preventive
  maintenance reminders); `INBOX_POLLING_ENABLED=true` reads the connected mailboxes every
  `INBOX_POLL_MINUTES` (default 5). Mailbox passwords are stored encrypted with
  `AI_SETTINGS_ENCRYPTION_KEY`: without it no mailbox can be connected. Mailboxes are connected on
  the Inbox page (Factory / Super Admin); Gmail needs an app password.
- `SIMULATOR_ENABLED=true` makes the API generate a live sensor event stream.
  The Overview page only reads it (`GET /api/sensors/snapshot`); without the
  simulator the data moves only when an Operator presses *Simulate tick*.

---

## 🔌 API overview

| Route | Purpose |
|---|---|
| `/api/auth/{login,refresh,logout,me}` | Cookie/JWT authentication |
| `/api/ask` | Ask a question (RAG + LLM) |
| `/api/agents`, `/api/agents/{id}/run` | List and run agents |
| `/api/approvals`, `/api/approvals/{id}/{approve,reject}` | Server-side approval queue (`approvals.decide`; High risk needs `approvals.decide_high`; reject needs a reason) |
| `/api/users`, `/api/roles`, `/api/permissions`, `/api/factories`, `/api/workers`, `/api/account` | User, role, factory and worker-profile management, scoped by factory and line ([ACCESS_CONTROL.md](ACCESS_CONTROL.md)) |
| `/api/identity/{rfid-reads,reads,readers,overview,tracks,associations,simulator}` | RFID read ingestion, reader location mappings, track-to-worker identity associations, manual review, RFID simulator ([IDENTITY_ASSOCIATION.md](IDENTITY_ASSOCIATION.md)) |
| `/api/iot/{ingest,device,overview,machines,state-history,production,devices,bridge,contract,simulator}` | Machine telemetry and counter ingestion, machine states and history, production reports and corrections, IoT device configuration and keys, MQTT bridge status, IoT simulator ([IOT_INTEGRATION.md](IOT_INTEGRATION.md)) |
| `/api/analytics/{metrics,overview,production,machines,workforce,activity,insights,reports}` | Factory analytics, metric definitions, operational insights, reports and CSV / PDF exports ([ANALYTICS.md](ANALYTICS.md)) |
| `/api/planning/*` and the order fields of `/api/production/orders` | Production planning: context, allocations, targets, capacity, daily plans, monitoring, exceptions, reports ([PLANNING.md](PLANNING.md)) |
| `/api/inbox/{mailboxes,messages,attachments}` | Factory mailboxes (connect, test, read now), the mail read from them, a draft document from an attachment, an AI reply draft (`messages/{id}/reply-draft`; never sent), dismiss / reopen |
| `/api/documents/*`, `/api/inventory/*`, `/api/notifications` | Factory documents (catalog, create / generate, save, submit, review, approve, files and AI, exports, status board), store items and stock ledger, the caller's notifications ([DOCUMENTS.md](DOCUMENTS.md)) |
| `/api/audit` | Append-only audit log of decisions (Admin) |
| `/api/brief/morning` | Morning brief |
| `/api/line-board` | Line metrics, `POST /refresh` |
| `/api/sensors/{ingest,live,latest}` | Sensor readings |
| `/api/qc/inspections`, `/{id}`, `/{id}/image`, `/{id}/review`, `/{id}/retry` | Garment inspections: upload (multipart, `Idempotency-Key`), results, review |
| `/api/qc/summary`, `/api/qc/categories`, `/api/qc/vision/status` | Quality metrics, defect taxonomy (Admin edits), vision provider status |
| `/api/qc/{defects,flag}` | Seeded weekly QC grid (API only, not shown in the UI) |
| `/api/vision/analyze` | Retired simulated demo: `410 Gone` |
| `/api/floor-alerts` | Floor alerts, `PATCH /{id}` |
| `/api/rag/{ingest,reindex,documents,status}` | RAG index management |
| `/api/settings/llm` | LLM settings (admin) |
| `/hubs/factory` | SignalR: `sensorReading`, `lineBoardUpdated`, `floorAlert` |

---

## 🧪 Scripts

Dev and test scripts live in `frontend/scripts/`. Run them from `frontend/`:

```bash
npm run smoke         # static contract checks, Ask-mode logic, admin-proxy runtime check
npm run e2e           # browser E2E + authenticated RAG eval on a disposable stack (needs Docker)
npm run test:rag      # RAG golden-set eval (needs RAG_EVAL_BASE_URL + test credentials)
npm run probe         # hit every page on a running Next.js server (BASE, default :3000)
npm run sensor:live -- --entity M-101 --vibration 6.4 --temp 82   # push one sensor reading
npm run lint
```

Backend integration tests, from `BunonBrain.Backend/`:

```bash
dotnet test BunonBrain.Backend.sln
```

- They never read the repo-root `.env` and never touch your configured
  database. Hosts run in the `Testing` (no database) or `IntegrationTesting`
  environment, and `IntegrationTesting` refuses to start against a
  non-local database.
- With **Docker Desktop running**, the database tests start a disposable
  `pgvector/pgvector:pg16` container (random test-only credentials, removed
  afterwards). They then run migrations and seeding and cover login, refresh,
  logout, roles, and RAG ingest and retrieval on real pgvector. Without
  Docker those tests are reported as skipped.
- Every outbound HTTP call is intercepted, so no test can reach a paid LLM
  or embedding provider. The OpenAI paths run against local fakes.

Browser end-to-end tests (Playwright), from `frontend/`, with Docker Desktop running:

```bash
npx playwright install chromium   # once
npm run e2e
```

`npm run e2e` (`e2e/run-e2e.mjs`):

1. Starts a disposable `pgvector/pgvector:pg16` container (random credentials,
   removed afterwards).
2. Starts the built API on it in `IntegrationTesting` mode, which ignores
   `.env` and accepts only a local database.
3. Starts a local fake OpenAI-compatible model (`LLM_BASE_URL`), with every
   other outbound call blocked by a dead proxy.
4. Builds and starts Next.js without the root `.env`.
5. Runs the authenticated RAG golden-set eval (`scripts/test-rag.mjs`) and the
   Playwright suite in `e2e/tests`: login and protected routes, approvals and
   audit, and Ask's Live / Demo / No source labels.

It leaves `.next` as a test build, so run `npm run build` again afterwards.

`npm run test:rag` alone needs `RAG_EVAL_BASE_URL` (a local test API) and
`RAG_EVAL_EMAIL` / `RAG_EVAL_PASSWORD`. It refuses non-local targets and APIs
wired to a hosted LLM or hosted embeddings.

Python RAG tests, from `rag/`:

```bash
pip install -r requirements-dev.txt
python -m pytest -q
```

---

## 🐳 Docker

Build the API image from the repo root:

```bash
docker build -f BunonBrain.Backend/BunonBrain.Api/Dockerfile -t bunonbrain-api:dev .
docker run -p 8080:8080 -e BUNONBRAIN_DB="..." -e JWT_SIGNING_KEY="..." bunonbrain-api:dev
```

The container listens on port 8080 and runs in Production mode. No secrets are
baked into the image.

---

## 🌐 Live deployment

| | URL |
|---|---|
| Website | https://bunonbrain.vercel.app |
| API | https://bunonbrain-api-8792.onrender.com (`GET /health`) |
| PDF RAG | https://bunonbrain-rag.onrender.com (`GET /health`) |

- The **website** runs on **Vercel** (root directory `frontend/`) and forwards `/api/*` and
  `/hubs/*` to the API. Its `NEXT_PUBLIC_API_URL` and `DOTNET_API_URL` are built in, so after
  changing them redeploy without the build cache.
- The **API** and the **RAG service** run on **Render** in Singapore, with the database on
  **Supabase**; they are described in [`render.yaml`](render.yaml). The API is on the Starter plan
  (always on) with a 1 GB disk at `/app/App_Data` for uploaded files. The RAG service is on the
  free plan: it sleeps after 15 idle minutes and wakes on the next question (about a minute).
- Both build `main` automatically: a merged pull request goes live a few minutes later, and the
  API applies pending database migrations when it starts. Keep `AI_SETTINGS_ENCRYPTION_KEY` the
  same: AI keys and mailbox passwords stored in the database are encrypted with it.

---

## 📁 Project structure

```
BunonBrain/
├── frontend/                  Next.js app
│   ├── src/app/               pages (/app, /app/ask, /app/qc, ...) and admin proxy routes
│   ├── src/components/        UI components
│   ├── src/store/             Zustand stores
│   ├── src/services/          client services and demo datasets
│   ├── src/i18n/              English strings
│   └── scripts/               smoke, probe, RAG eval, sensor push
├── BunonBrain.Backend/      .NET 10 solution
│   ├── BunonBrain.Api/             controllers, SignalR hub, middleware, Program.cs
│   ├── BunonBrain.Application/     interfaces, DTOs, validation, RAG scoring
│   ├── BunonBrain.Infrastructure/  EF Core, migrations, seed, services, embeddings
│   └── BunonBrain.Domain/          entities and enums
├── database/                  where the schema, migrations and seed data live
├── rag/                       standalone Python PDF RAG (LangChain + Qdrant + Gemini)
├── computer-vision/           standalone Python CV service: YOLO person detection + ByteTrack,
│                              zone association, pose-based activity recognition, events to the
│                              monitoring API (see its README and docs/ACTIVITY_RECOGNITION.md)
├── ARCHITECTURE.md            system diagrams
├── ACCESS_CONTROL.md          roles, permissions, scope rules, API and page access
├── MONITORING_EVENTS.md       the monitoring event contract (producers, alerts, real time)
├── IDENTITY_ASSOCIATION.md    verified worker identity: RFID + reader mapping + assignment + camera zone
├── IOT_INTEGRATION.md         machine monitoring, production counters, MQTT / HTTP / ESP32 / gateway integration
├── ANALYTICS.md               factory analytics: KPI definitions, insights, reports, permissions
├── DOCUMENTS.md               factory documentation automation: types, workflow, AI, store, permissions
├── PLANNING.md                production planning: lifecycle, allocation, targets, capacity, plans, exceptions, permissions
├── deploy/                    local MQTT broker (Mosquitto, per-device ACL) and example ESP32 firmware
└── README.md
```

---

## 📄 License

[MIT](LICENSE)
