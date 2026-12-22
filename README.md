<div align="center">

<img src="frontend/public/brand/icon-512.png" alt="BunonBrain logo" width="104" />

# BunonBrain

### One operating system for the whole garment floor.

**Smart Factory. Stronger RMG.** · Built for Bangladesh's garment (RMG) factories

Production, quality, merchandising, LC and bank documents, compliance, purchasing, attendance,
the medical centre and approvals in one system, with the factory inbox and AI working alongside
the people who decide.

<br />

<a href="https://bunonbrain.vercel.app/explore-demo"><img src="https://img.shields.io/badge/%E2%96%B6%20Try%20the%20live%20demo-no%20sign--up-059669?style=for-the-badge" alt="Try the live demo" /></a>
<a href="https://bunonbrain.vercel.app"><img src="https://img.shields.io/badge/Website-bunonbrain.vercel.app-10263D?style=for-the-badge" alt="Website" /></a>
<a href="#-demo-video"><img src="https://img.shields.io/badge/Demo%20video-watch-E8A33D?style=for-the-badge" alt="Demo video" /></a>

<br />

![Next.js](https://img.shields.io/badge/Next.js-15.5-000000?logo=nextdotjs&logoColor=white)
![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-pgvector-4169E1?logo=postgresql&logoColor=white)
![Python](https://img.shields.io/badge/Python-3.11-3776AB?logo=python&logoColor=white)
![SignalR](https://img.shields.io/badge/Real--time-SignalR-5C2D91)
![MQTT](https://img.shields.io/badge/IoT-MQTT-660066?logo=mqtt&logoColor=white)
![API](https://img.shields.io/website?url=https%3A%2F%2Fbunonbrain-api-8792.onrender.com%2Fhealth&label=API&up_message=online&down_message=offline)
![License](https://img.shields.io/badge/license-MIT-green)

</div>

---

<div align="center">

### 🖥 The homepage, scrolling

<a href="https://bunonbrain.vercel.app">
  <img src=".github/readme/homepage-scroll.webp" alt="The BunonBrain homepage scrolling from top to bottom" width="820" />
</a>

<sub>The live homepage at <a href="https://bunonbrain.vercel.app">bunonbrain.vercel.app</a>, playing top to bottom.</sub>

</div>

<details>
<summary><b>📜 Scroll through the full homepage yourself</b></summary>
<br />
<p align="center"><img src=".github/readme/homepage-full.jpg" alt="The full BunonBrain homepage" width="760" /></p>
</details>

---

## 📑 Contents

[At a glance](#-at-a-glance) ·
[The problem](#-the-problem) ·
[The solution](#-the-solution) ·
[Product tour](#-product-tour) ·
[Live demo](#-try-the-live-demo) ·
[Features](#-everything-it-does) ·
[Responsible AI](#-designed-to-be-trusted) ·
[Architecture](#-architecture) ·
[Tech stack](#-tech-stack) ·
[Quality](#-engineering-quality) ·
[Run it locally](#-run-it-locally) ·
[Deployment](#-deployment) ·
[Project structure](#-project-structure)

---

## 📊 At a glance

<div align="center">

| 🧩 **22** | 👥 **28** | 📄 **71** | 🏢 **12** | 🧪 **2,800+** |
|:---:|:---:|:---:|:---:|:---:|
| modules in production | roles, one for every desk | factory document types | departments covered | automated backend tests |

</div>

**Why it matters:** garments earn about **81%** of Bangladesh's exports (**$39.3B** of $48.3B in
FY2024-25), across **2,100+** active BGMEA factories, yet the sector's Industry 4.0 maturity scores
only **1.91 / 5**. Every factory moves tens of millions of dollars a year through documents where
one small mistake is costly. *Sources are listed on the website's [about page](https://bunonbrain.vercel.app/about#market).*

---

## 🔥 The problem

> **Garment factories run on information that arrives late, and is typed twice.**

| | Problem | What it costs |
|:---:|---|---|
| ⏱ | **Information arrives after the hour is lost** | A stopped machine or a pile of bundles is noticed on a floor walk and reported at the end of the shift. |
| 📉 | **Plans drift from the floor** | Plans live in spreadsheets and are compared with actual output days later, too late to rebalance. |
| ⌨️ | **The same data typed ten times** | Style, PO, quantity and colour breakdown are retyped into the BOM, booking, plan, invoice and packing list. |
| 📥 | **Hours lost in the inbox** | Buyer, supplier and bank mail is read and its attachments copied into spreadsheets by hand, every day. |
| 🏦 | **Small mismatches stop payments** | An invoice that disagrees with the LC, or late documents, and the bank raises a discrepancy. |
| 🗂 | **Decisions and deadlines leave no record** | Approvals happen verbally, licenses lapse unnoticed, and nobody can say later who decided and why. |

---

## 💡 The solution

**One platform, seven outcomes.** Each solution combines the modules one part of the plant needs.

| | Solution | What it gives the factory |
|:---:|---|---|
| 👷 | **Workforce Management** | Worker register, assignments, attendance, shifts, leave and overtime with approvals |
| 🏭 | **Factory Operations** | Live floor map, line board, floor alerts, machines over MQTT and the monitoring room |
| 🧵 | **Production Management** | Orders, styles, plans, hourly output, line efficiency from SMV, WIP, delivery risk and line balancing |
| 🔍 | **Quality Management** | Photo inspection with AI defect detection, inspector review, DHU and defect rates |
| 🏦 | **Commercial & Compliance** | 71 document types, LC and bank checks, three-way matching, license and audit reminders |
| 🩺 | **Worker Health & Safety** | The factory medical centre: emergencies, visits, medicines, checkups, referrals, private by design |
| 📈 | **Analytics & Intelligence** | Reports, AI agents, a knowledge assistant that reads PDF text, tables, charts and scans, and the Factory Brain graph |

**How it works:** **Connect** your records (mail, documents, output, photos; sensors and cameras when
ready) → **See** status calculated from them, shared by role → **Decide**: checks, agents and AI drafts
propose, authorised people approve → **Record**: every decision goes to an audit log that can't be edited.

---

## 🎬 Product tour

Real screens from the running application, on sample factory data.

<table>
  <tr>
    <td width="50%" valign="top">
      <img src="frontend/public/site/screens/overview.jpg" alt="Factory overview" /><br />
      <b>Factory overview</b><br /><sub>Floor status, key measures and the line status board for the day.</sub>
    </td>
    <td width="50%" valign="top">
      <img src="frontend/public/site/screens/floor-map.jpg" alt="Live floor map" /><br />
      <b>Live floor map</b><br /><sub>Every floor with its people, machines, open alerts and an OK / Watch / Act status.</sub>
    </td>
  </tr>
  <tr>
    <td valign="top">
      <img src="frontend/public/site/screens/monitoring.jpg" alt="Monitoring room" /><br />
      <b>Monitoring room & camera AI</b><br /><sub>Cameras, devices and alerts as they happen; simulated events are labelled.</sub>
    </td>
    <td valign="top">
      <img src="frontend/public/site/screens/brain.jpg" alt="Factory Brain graph" /><br />
      <b>Factory Brain</b><br /><sub>Floors, lines, machines, orders, buyers and risks drawn as one connected map.</sub>
    </td>
  </tr>
  <tr>
    <td valign="top">
      <img src="frontend/public/site/screens/qc.jpg" alt="Quality inspections" /><br />
      <b>Quality inspections</b><br /><sub>Model predictions next to inspectors' verified outcomes.</sub>
    </td>
    <td valign="top">
      <img src="frontend/public/site/screens/approvals.jpg" alt="Approvals queue" /><br />
      <b>Approvals</b><br /><sub>Recommendations with their reasoning and a decision by an accountable person.</sub>
    </td>
  </tr>
  <tr>
    <td valign="top">
      <img src="frontend/public/site/screens/workforce.jpg" alt="Workforce overview" /><br />
      <b>Workforce</b><br /><sub>Headcount, attendance, leave, overtime and performance from the factory's records.</sub>
    </td>
    <td valign="top">
      <img src="frontend/public/site/screens/integrations.jpg" alt="Integrations" /><br />
      <b>Data sources</b><br /><sub>RFID and attendance readers, machine sensors and counters, with when each last reported.</sub>
    </td>
  </tr>
</table>

### 🎥 Demo video

<p align="center">
  <a href="https://www.youtube.com/watch?v=g3HMfyzeR7I"><img src=".github/readme/demo-video.jpg" alt="Watch the BunonBrain demo video" width="720" /></a>
</p>

---

## 🚀 Try the live demo

<p align="center">
  <a href="https://bunonbrain.vercel.app/explore-demo"><b>bunonbrain.vercel.app/explore-demo</b></a> · no sign-up, no password
</p>

The demo opens a session by itself. **Choose a team, then a role**, and you land on that role's real
dashboard with exactly the access that role has. Come back any time to switch role. It runs on a
separate demo database with sample data, restored every day.

<p align="center">
  <img src=".github/readme/explore-demo-teams.jpg" alt="The demo's team picker: six teams with a photo each" width="820" />
</p>

| Team | Roles you can try |
|---|---|
| 🏢 **Management & administration** | Super Admin · Factory Admin · Factory Manager · Management Viewer |
| 🧵 **Production & quality** | Production Supervisor · IE / Planning Officer · QC / QA Officer · Maintenance Officer |
| 👷 **People & compliance** | HR / Attendance Officer · Compliance Officer · Worker |
| 📦 **Orders, stores & finance** | Merchandiser · Commercial / Shipping · Procurement / Purchase · Store / Inventory · Accounts / Finance · Document Controller |
| 📹 **Security & monitoring** | Monitoring Operator · Security / Gate Officer · IT / Device Administrator |
| 🩺 **Healthcare** | Medical Admin · Doctor · Nurse · Medical Officer · Medical Store Officer · Welfare Officer · Health & Safety Officer · External Referral Coordinator |

<details>
<summary><b>🩺 See the Healthcare team in the demo</b></summary>
<br />
<p align="center"><img src=".github/readme/explore-demo-healthcare.jpg" alt="The Healthcare team's eight roles in the demo" width="820" /></p>
</details>

---

## 🧭 Everything it does

All **22 modules** are in production. Open an area for the details.

<details open>
<summary><b>🧵 Production & quality</b></summary>

- **Production planning:** orders with a lifecycle and history, garment styles and operation
  bulletins (SMV), allocation of orders over lines, versioned targets, capacity estimates that say
  what is missing instead of guessing, and daily plans with review, approval and publication.
- **Output and efficiency:** hourly output recorded or imported, planned vs actual, line efficiency
  from SMV, WIP between stages, delivery risk per order, time-study bottlenecks and line-balancing
  proposals that need an approval before they change the layout.
- **Line board & floor alerts:** line status for the day, alerts stored by the backend and pushed
  live over SignalR.
- **Quality inspection:** garment photos analysed for defects with boxes (configurable vision
  provider), inspector review and corrections, inspection history, DHU and defect rates from
  reviewed records.
- **Machine monitoring (IoT):** machines running, idle, stopped or in error from sensor telemetry,
  production counts from piece counters, device health; MQTT, HTTP device keys and a simulator
  through one pipeline. Simulated and real data never mix.
- **Maintenance:** breakdown and maintenance records with the cause of each stoppage, preventive
  plans with reminders and spare-part requisitions checked against store stock.

</details>

<details>
<summary><b>🏦 Documents, commercial & compliance</b></summary>

- **Document automation:** 71 document types across 12 departments: reports generated from records,
  forms with server-side calculations (AQL, 4-point fabric scoring, costing, wages, stock), uploads
  read by rules first and AI only for missing fields, versions, approval by type and risk, and
  PDF / Excel / Word downloads.
- **Catch the mistake in the factory, not at the bank:** invoice ↔ packing list ↔ LC (with accepted
  amendments), supplier bill ↔ PO ↔ goods received (three-way match), salary sheet ↔ payroll input,
  goods at the gate ↔ approved gate pass, suppliers against the approved list.
- **Commercial, LC & banking:** export and BTB LCs with the 75% limit, UD / UP, EXP, bills of
  exchange and shipment documents, checked before the bank sees them.
- **Merchandising:** buyer orders and milestones; POs, tech packs and spec sheets uploaded in
  versions, values extracted with their quoted source, conflicts between documents flagged.
- **Email inbox & AI replies:** factory mailboxes read over IMAP (nothing is sent automatically);
  an attachment becomes a draft document in one click; replies drafted for a person to send.
- **Compliance & licenses:** reminders 30, 15 and 7 days before a license expires; fire drills,
  audits and training on record.
- **Procurement, store & accounts:** approved suppliers, supplier POs, goods received notes, a stock
  ledger and supplier bills matched three ways before payment.

</details>

<details>
<summary><b>📹 Live floor: monitoring, cameras & the Factory Brain</b></summary>

- **Live floor map:** every production floor with its people, machines, open alerts and an
  OK / Watch / Act status.
- **Monitoring room:** camera grid, event timeline and alerts (acknowledge, escalate, resolve,
  dismiss), live over SignalR and scoped per factory and line.
- **Camera AI:** a browser webcam sends frames to the server, which asks a vision model about
  people, helmets, safety vests and possible incidents; confirmed changes become events and
  alerts. Nothing to install.
- **Computer vision service (Python):** YOLO person detection, ByteTrack tracking and zone
  association, with optional pose-based activity recognition ([computer-vision/](computer-vision/)).
  No face recognition and no productivity scoring.
- **Verified worker identity:** a camera track is linked to a worker only when an active RFID card
  is read at that worker's workstation and exactly one person is in its camera zone; anything
  unclear goes to a manual review queue.
- **Factory Brain:** floors, lines, machines, orders, buyers, styles, targets and risks as one
  connected graph.

</details>

<details>
<summary><b>👷 People: workforce, attendance & the medical centre</b></summary>

- **Workforce management:** worker profiles, workstation assignments and transfers, RFID cards,
  appointment letters with minimum-wage and house-rent checks, adolescent workers flagged.
- **Attendance & shifts:** shifts, attendance, breaks, corrections, leave and overtime with
  approvals, in each factory's own time zone (Dhaka by default).
- **Medical centre & worker health:** emergencies raised from the floor and answered live; visits
  with vital signs and triage; prescriptions with allergy warnings; a medicine store dispensed
  first-expiry-first-out; checkup campaigns, hospital referrals, occupational injuries and
  Bangla-first health awareness. **8 medical roles**, and clinical records open only to the medical
  team ([MEDICAL.md](MEDICAL.md)).

</details>

<details>
<summary><b>🤖 AI, analytics & approvals</b></summary>

- **Ask BunonBrain (multimodal RAG):** answers questions from the factory's manuals, policies and
  PDFs with hybrid retrieval (vector + keyword) and cites its sources. A PDF's text, tables,
  charts, graphs, diagrams, pictures and scanned pages are all read: tables become Markdown, and a
  vision model writes down what each chart, picture or scanned page shows, so the numbers in a chart
  can be found by search. Each source in an answer says what kind it is (text, table, chart, scan)
  and shows the picture it came from. Each company has its own knowledge store, plus a shared
  library. Details: [MULTIMODAL_RAG.md](MULTIMODAL_RAG.md).
- **Agents & insights:** agent runs with a risk tier; risky actions wait in an approval queue.
  Rule-based operational insights come with their evidence.
- **Reports & analytics:** factory, production, machine, workforce and activity analytics; daily,
  weekly and monthly reports as CSV and PDF, scoped and audited.
- **Approvals & workflow:** approvals by risk; high-risk decisions need a higher permission and a
  rejection needs a reason. Every decision goes to an append-only audit log.
- **Works without AI keys:** with no provider configured, the assistant and agents switch to a
  clearly labelled demo mode instead of failing.

</details>

<details>
<summary><b>🔐 Access control</b></summary>

- **28 roles** (20 plant roles and 8 medical roles), each with its own menu and home page.
- Permission-based and scoped by **factory and production line**, enforced by the server on every
  request. Each factory's data is kept apart: a record outside the caller's factories answers 404.

</details>

---

## 🛡 Designed to be trusted

| | Principle | In practice |
|:---:|---|---|
| 🧑‍⚖️ | **People decide, software proposes** | Agents, vision models and AI drafts recommend. An authorised person approves, and the decision is recorded. |
| 🔐 | **Access that matches the org chart** | 28 roles; factory and line scope enforced by the server on every request; each factory's data kept apart. |
| 🩺 | **Health records stay with the medical team** | Clinical records open only to medical roles, administrators included, and every opening is logged. Management sees anonymised counts. |
| 🔢 | **Numbers you can trace** | Efficiency, WIP, DHU, stock and LC positions are calculated from records, with nothing estimated or filled in. |
| 🏷 | **Simulated data is labelled** | Simulator and demo data are marked as such and never mixed with real records. |
| 👁 | **No face recognition** | Identity comes from RFID cards at assigned workstations, never from a face or appearance. |

**Built for Bangladesh:** export and BTB LCs with the 75% limit, UD / UP, EXP, GRN, AQL and packing
lists as plants file them; Dhaka time by default; local wage rules; and the roles of an RMG plant
from merchandiser to the medical centre.

---

## 🏗 Architecture

```mermaid
flowchart LR
    user(["👷 Browser<br/>office · floor · phone"])

    subgraph V["Vercel"]
        web["Next.js 15 website + app<br/>/api and /hubs forwarded"]
    end

    subgraph R["Render · Singapore"]
        api["ASP.NET Core 10 API<br/>auth · permissions · audit<br/>planning · documents · QC · medical"]
        hubs["SignalR hubs<br/>factory · monitoring · medical"]
        rag["Multimodal RAG service<br/>LangChain + Qdrant + vision"]
        api --- hubs
    end

    subgraph S["Supabase"]
        db[("PostgreSQL + pgvector<br/>production database")]
        demo[("Demo database<br/>reset every day")]
    end

    ai["AI providers<br/>OpenAI · Gemini · Anthropic"]
    iot["Machines & sensors<br/>MQTT · HTTP"]
    cv["Computer vision<br/>YOLO + ByteTrack"]
    mail["Factory mailboxes<br/>IMAP"]

    user --> web --> api
    api --> db
    api --> demo
    api --> rag
    api -.->|optional| ai
    rag -.-> ai
    iot --> api
    cv --> api
    mail --> api
```

- The browser talks only to the website, which forwards `/api/*` and `/hubs/*` to the API.
- The API owns all data and every AI call. Without AI keys it still runs, with labelled demo answers.
- A demo session is routed to its own database; real users and background jobs never touch it.

---

## 🧰 Tech stack

| Layer | Technology |
|---|---|
| **Frontend** | Next.js 15.5 (App Router), TypeScript, Tailwind CSS, Zustand, React Hook Form + Zod, Recharts, React Flow, Three.js (React Three Fiber), Framer Motion, SignalR client |
| **Backend** | ASP.NET Core 10, EF Core + Npgsql, FluentValidation, JWT + BCrypt, SignalR, MQTTnet, MailKit (IMAP), PdfPig, SkiaSharp, Swagger |
| **Data** | PostgreSQL with pgvector (Supabase), separate demo database |
| **AI** | OpenAI, Google Gemini or Anthropic (chosen in Settings), embeddings for retrieval, vision models for QC, camera AI and reading PDF charts and scans |
| **Python services** | Multimodal RAG: LangChain, Qdrant, PyMuPDF (tables and figures), a vision model for charts, diagrams and scans · Computer vision: FastAPI, Ultralytics YOLO, ByteTrack, OpenCV, PyTorch |
| **Hosting** | Vercel (website), Render (API with a persistent disk, RAG), Supabase (databases) |
| **Testing** | xUnit + Testcontainers (real PostgreSQL), Playwright end-to-end, pytest |

---

## ✅ Engineering quality

- **2,800+ automated backend tests** (xUnit), including database tests on a real PostgreSQL +
  pgvector container and an endpoint access matrix that checks every role against every route.
- **Browser end-to-end tests** (Playwright) on a disposable stack, plus a RAG golden-set evaluation.
- **No test can reach a paid AI provider:** every outbound call is intercepted or faked.
- **Security by default:** security headers and a Content Security Policy on the website,
  permission checks on every request, rate limiting, encrypted AI keys and mailbox passwords, and
  an append-only audit log.

---

## 💻 Run it locally

<details>
<summary><b>Prerequisites</b></summary>

- Node.js 20+
- .NET 10 SDK
- PostgreSQL with the pgvector extension (Supabase, Docker or local)
- Python 3.11 (only for `rag/` and `computer-vision/`)

</details>

<details>
<summary><b>1 · Environment</b></summary>

One `.env` at the repo root configures everything (website, API and `rag/`):

```bash
cp .env.example .env        # then fill in BUNONBRAIN_DB, keys, etc.
```

Every option is explained in [`.env.example`](.env.example). The file is git-ignored: never commit
real values. Real shell or Docker environment variables always win over the file.

</details>

<details>
<summary><b>2 · Database</b></summary>

Use **Supabase**: take the *Session pooler* connection string from Dashboard → Connect and put it in
`BUNONBRAIN_DB`.

Or run PostgreSQL with pgvector in Docker:

```bash
docker run -d --name fb-pg -p 5432:5432 \
  -e POSTGRES_PASSWORD=postgres -e POSTGRES_DB=bunonbrain \
  pgvector/pgvector:pg16
```

</details>

<details>
<summary><b>3 · Backend API</b></summary>

```bash
cd BunonBrain.Backend/BunonBrain.Api
dotnet run                  # reads the repo-root .env
```

The API listens on `http://localhost:5000`. On startup it creates the `vector` extension, applies
EF Core migrations and seeds the base data.

- Health check: `GET /health`
- Swagger UI (Development only): `/swagger`
- Create the first **Super Admin** with `SEED_ADMIN_EMAIL` / `SEED_ADMIN_PASSWORD`, then sign in at `/login`.

</details>

<details>
<summary><b>4 · Website</b></summary>

```bash
cd frontend
npm install
npm run dev                 # reads the repo-root .env
```

Open **http://localhost:3000**. Requests to `/api/*` go to the API URL in `NEXT_PUBLIC_API_URL` /
`DOTNET_API_URL` (default `http://localhost:5000`).

</details>

<details>
<summary><b>5 · Multimodal PDF RAG service (optional)</b></summary>

```bash
cd rag
py -3.11 -m venv venv && venv\Scripts\activate      # macOS/Linux: source venv/bin/activate
pip install -r requirements.txt -r requirements-local.txt
# set GOOGLE_API_KEY and the PYRAG_* keys in the repo-root .env
python ingest.py --pdf data/your-file.pdf --recreate
python ask.py "your question"
```

Tables, charts, diagrams, pictures and scanned pages are read by default. The vision model is set
with `PYRAG_VISION_PROVIDER` / `PYRAG_VISION_MODEL` (`google` or `openai`; unset, the answering model
is used). `PYRAG_MULTIMODAL=false` gives the old text-only pipeline exactly.

Details: [rag/README.md](rag/README.md) · [MULTIMODAL_RAG.md](MULTIMODAL_RAG.md)

</details>

<details>
<summary><b>6 · Computer vision service (optional)</b></summary>

```bash
cd computer-vision
py -3.11 -m venv .venv && .venv\Scripts\activate     # macOS/Linux: source .venv/bin/activate
pip install torch==2.6.0 torchvision==0.21.0 --index-url https://download.pytorch.org/whl/cpu
pip install -r requirements-dev.txt
python scripts/download_model.py                     # YOLO11n weights into models/
copy .env.example .env                               # set CV_API_KEY and CV_BACKEND_SERVICE_KEY
python -m uvicorn app.main:create_app --factory --host 127.0.0.1 --port 8100
```

The API needs the same key in the repo-root `.env` (`CV_SERVICE_KEY`, at least 32 characters) and
the factories it may serve (`CV_SERVICE_FACTORIES`, e.g. `MAIN`). Start a camera with
`POST /cameras/{id}/start` (header `X-API-Key`) and watch its events in the **Monitoring room**.
Details: [computer-vision/README.md](computer-vision/README.md).

</details>

<details>
<summary><b>⚙ Configuration reference</b></summary>

| App | How it finds the root `.env` | Main keys |
|---|---|---|
| Next.js | `frontend/next.config.mjs` loads it | `NEXT_PUBLIC_API_URL`, `DOTNET_API_URL` |
| .NET API | `Program.cs` walks up from its working directory | `BUNONBRAIN_DB`, `JWT_SIGNING_KEY`, `SEED_ADMIN_*`, `LLM_*`, `RAG_EMBEDDING_*`, `CORS_ORIGINS`, `SIMULATOR_ENABLED` |
| Python RAG | `rag/config.py` loads `../.env` | `GOOGLE_API_KEY`, `PYRAG_*` (incl. `PYRAG_MULTIMODAL`, `PYRAG_VISION_*`) |

- Every API route except `/health` and `/api/auth/{login,refresh,logout}` needs a signed-in user.
- `JWT_SIGNING_KEY` (32+ bytes) is required in Production.
- **AI:** `LLM_PROVIDER` is `openai`, `gemini` or `anthropic`. An Admin can also set the provider,
  model and key in **Settings → Advanced**; saved settings are stored encrypted with
  `AI_SETTINGS_ENCRYPTION_KEY` and win over the `LLM_*` variables. Clearing them switches to demo mode.
- **Embeddings** are configured separately (`RAG_EMBEDDING_*`); with no key a local hash vectorizer
  is used. Re-embedding only runs after an Admin confirms the plan.
- **Quality inspection:** `QC_VISION_PROVIDER` = `llm` or `http` (your own model). Unset,
  inspections are stored for manual review and nothing is predicted. Images go to `QC_IMAGE_STORAGE_PATH`.
  When the AI finds a major or critical defect, the factory's QC / QA Officers and the Production
  Supervisors of the inspection's line are notified in their bell at once (one alert per inspection).
- **Production:** set `PRODUCTION_TIME_ZONE` to the plant's zone; lines, shifts and styles are added
  on Production → Setup.
- **Merchandising:** `MERCH_EXTRACTION_PROVIDER` is `rules` (default), `llm` or `none`; originals go
  to `MERCH_DOCUMENT_STORAGE_PATH`.
- **Documents and inbox:** `DOCUMENT_AUTOMATION_ENABLED=true` runs the document automation every 30
  minutes; `INBOX_POLLING_ENABLED=true` reads mailboxes every `INBOX_POLL_MINUTES` (default 5).
  Mailbox passwords are encrypted with `AI_SETTINGS_ENCRYPTION_KEY`.
- **Simulator:** `SIMULATOR_ENABLED=true` generates a live sensor stream for the Overview page.

</details>

<details>
<summary><b>🔌 API overview</b></summary>

| Route | Purpose |
|---|---|
| `/api/auth/{login,refresh,logout,me}` | Cookie / JWT authentication |
| `/api/auth/demo/*` | The interactive demo: open a session, switch role |
| `/api/ask` | Ask a question (multimodal RAG + LLM); sources carry their kind and picture link |
| `/api/ask/images/{store}/{assetId}` | The picture behind a cited chart, diagram or scanned page |
| `/api/agents`, `/api/agents/{id}/working`, `/api/agents/{id}/run` | Agents per company: list, how each works (live readings + question + history), run |
| `/api/approvals`, `/api/approvals/{id}/{approve,reject}` | Approval queue by risk |
| `/api/users`, `/api/roles`, `/api/permissions`, `/api/factories`, `/api/workers`, `/api/account` | Users, roles, factories and workers, scoped by factory and line |
| `/api/production/*`, `/api/planning/*` | Orders, styles, plans, output, summary, risk, bottlenecks, balancing, targets, capacity |
| `/api/qc/*` | Garment inspections, review, quality metrics and defect taxonomy |
| `/api/merchandising/*` | Buyer orders, milestones and versioned order documents |
| `/api/attendance/*`, `/api/overtime/*`, `/api/workstations/*` | Attendance, shifts, overtime and workstation assignments |
| `/api/documents/*`, `/api/inventory/*`, `/api/notifications` | Factory documents, store and stock ledger, notifications |
| `/api/inbox/*` | Factory mailboxes, messages, attachments and AI reply drafts |
| `/api/medical/*` | The medical centre |
| `/api/monitoring/*`, `/api/identity/*` | Monitoring events and alerts, camera sessions, RFID identity |
| `/api/iot/*` | Machine telemetry, states, production counters, devices, simulator |
| `/api/analytics/*` | Analytics, insights, reports and CSV / PDF exports |
| `/api/rag/*`, `/api/settings/llm` | Knowledge index, PDF upload (`/api/rag/ingest-pdf`) and AI settings (admin) |
| `/api/audit` | Append-only audit log |
| `/hubs/factory`, `/hubs/monitoring`, `/hubs/medical` | SignalR real-time updates |

</details>

<details>
<summary><b>🧪 Tests and scripts</b></summary>

Backend tests, from `BunonBrain.Backend/` (start Docker Desktop for the database tests):

```bash
dotnet test BunonBrain.Backend.sln
```

They never read the repo-root `.env` and never touch your database: database tests start a
disposable `pgvector/pgvector:pg16` container, and every outbound HTTP call is intercepted.

Website scripts, from `frontend/`:

```bash
npm run lint
npm run smoke         # static contract checks and the admin-proxy runtime check
npm run e2e           # Playwright end-to-end + RAG eval on a disposable stack (needs Docker)
npm run probe         # open every page of a running site (BASE, default :3000)
```

Python RAG tests, from `rag/`:

```bash
pip install -r requirements-dev.txt
python -m pytest -q
```

</details>

<details>
<summary><b>🐳 Docker</b></summary>

```bash
docker build -f BunonBrain.Backend/BunonBrain.Api/Dockerfile -t bunonbrain-api:dev .
docker run -p 8080:8080 -e BUNONBRAIN_DB="..." -e JWT_SIGNING_KEY="..." bunonbrain-api:dev
```

The container listens on port 8080 in Production mode. No secrets are baked into the image.

</details>

---

## 🌐 Deployment

| Service | URL | Hosting |
|---|---|---|
| 🌐 Website & app | https://bunonbrain.vercel.app | Vercel |
| 🚀 Interactive demo | https://bunonbrain.vercel.app/explore-demo | Vercel + demo database |
| ⚙ API | https://bunonbrain-api-8792.onrender.com (`GET /health`) | Render Starter, Singapore, always on |
| 📚 RAG service | https://bunonbrain-rag.onrender.com (`GET /health`) | Render free plan (sleeps when idle) |
| 🗄 Databases | Production and demo PostgreSQL | Supabase |

- Merging to `main` deploys automatically; the API applies pending database migrations on startup.
- The website's `NEXT_PUBLIC_API_URL` and `DOTNET_API_URL` are built in, so after changing them
  redeploy without the build cache.
- The API keeps uploaded files on a 1 GB disk at `/app/App_Data`. Keep `AI_SETTINGS_ENCRYPTION_KEY`
  unchanged: stored AI keys and mailbox passwords are encrypted with it.
- Render services are described in [`render.yaml`](render.yaml).

---

## 📁 Project structure

```
FactoryBrain/
├── frontend/                       Next.js website and app
│   ├── src/app/                    pages: the website, /app and /explore-demo
│   ├── src/components/             UI components
│   ├── src/content/site/           website content (modules, solutions, facts)
│   ├── src/store/                  Zustand stores
│   ├── public/                     brand, screenshots and photos
│   ├── e2e/                        Playwright end-to-end tests
│   └── scripts/                    smoke, probe, RAG eval, sensor push
├── BunonBrain.Backend/             .NET 10 solution
│   ├── BunonBrain.Api/             controllers, SignalR hubs, middleware, Program.cs
│   ├── BunonBrain.Application/     interfaces, DTOs, validation, domain rules
│   ├── BunonBrain.Infrastructure/  EF Core, migrations, seed and services
│   ├── BunonBrain.Domain/          entities and enums
│   └── BunonBrain.Api.Tests/       xUnit tests
├── rag/                            Python multimodal RAG service (LangChain + Qdrant + vision)
├── computer-vision/                Python CV service (YOLO + ByteTrack)
├── deploy/                         local MQTT broker and example ESP32 firmware
├── .github/readme/                 the README images
├── render.yaml                     Render services
├── MULTIMODAL_RAG.md               how PDF tables, charts and scans reach Ask
└── MEDICAL.md                      the medical centre in detail
```

---

<div align="center">

### Built by [shamiulriyad](https://github.com/shamiulriyad)

**BunonBrain** · *Smart Factory. Stronger RMG.*

[Website](https://bunonbrain.vercel.app) · [Live demo](https://bunonbrain.vercel.app/explore-demo) · [MIT License](LICENSE)

<sub>Team photos in the demo are from Pexels. Everything in the demo is sample data.</sub>

</div>
