<div align="center">

<a href="https://bunonbrain.vercel.app"><img src=".github/readme/v3/hero.webp" alt="BunonBrain, the brain of a garment factory. The floor board shows yesterday's output, attendance, alerts and approvals for a sample factory." width="100%" /></a>

# BunonBrain

**The operating system for Bangladesh's garment factories.**

It connects the production plan, the sewing floor, the document desk and the medical centre,<br />
checks them against each other, and brings the right person a decision to make.

[![Live demo](https://img.shields.io/badge/Open_the_live_demo-no_password-CFDC5A?style=for-the-badge&labelColor=0c0c0c)](https://bunonbrain.vercel.app/explore-demo)
[![Website](https://img.shields.io/badge/Website-bunonbrain.vercel.app-3a3a3a?style=for-the-badge&labelColor=0c0c0c)](https://bunonbrain.vercel.app)
[![Demo video](https://img.shields.io/badge/Demo_video-YouTube-3a3a3a?style=for-the-badge&labelColor=0c0c0c)](https://www.youtube.com/watch?v=g3HMfyzeR7I)

![Next.js 15.5](https://img.shields.io/badge/Next.js-15.5-161616?logo=nextdotjs&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10-161616?logo=dotnet&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-pgvector-161616?logo=postgresql&logoColor=white)
![Python 3.11](https://img.shields.io/badge/Python-3.11-161616?logo=python&logoColor=white)
![MQTT](https://img.shields.io/badge/IoT-MQTT-161616?logo=mqtt&logoColor=white)
![API status](https://img.shields.io/website?url=https%3A%2F%2Fbunonbrain-api-8792.onrender.com%2Fhealth&label=API&up_message=online&down_message=offline&labelColor=161616)
![MIT license](https://img.shields.io/badge/License-MIT-161616)

[Tour](#product-tour) · [Problem](#the-problem) · [Features](#all-21-features) · [Architecture](#architecture) · [Trust](#designed-to-be-trusted) · [Stack](#technology) · [Quality](#engineering-quality) · [Run it](#run-it-locally)

</div>

---

## Product tour

<p align="center">
  <img src=".github/readme/v3/tour.webp" alt="Animated tour of eight real screens: floor board, planning, production, LC check, Ask, approvals, medical centre and Factory Brain" width="100%" />
</p>
<p align="center"><sub>Eight screens from the running application, on sample factory data.</sub></p>

### Judge it in five minutes

Open **[bunonbrain.vercel.app/explore-demo](https://bunonbrain.vercel.app/explore-demo)**, choose a team, then a role. There is no sign-up and no password.

| Step | Open as | Look at | What it proves |
|:---:|---|---|---|
| 1 | Factory Admin | **Home**, then **Factory Brain** | One picture of the plant, built from its own records |
| 2 | IE / Planning Officer | **Planning & targets** | Lines and orders compared with the published plan |
| 3 | QC / QA Officer | **Inspect a garment** | AI finds and explains a defect; an inspector decides |
| 4 | Commercial / Shipping Officer | **Documents** | An invoice is checked against its LC as you save it |
| 5 | Factory Admin | **Ask BunonBrain** | An answer with the manual page it came from |
| 6 | Factory Manager | **Approvals** | Repair advice that a machine alert started, with the manual pages it used |
| 7 | Doctor | **Medical centre** | Records that even the Factory Admin can't open |

> [!NOTE]
> The demo opens the workspace of a sample company, NextGen Apparel Ltd, with AI switched on. What you change there is saved and other visitors can see it.

<details>
<summary><b>See the demo's team picker and all 22 roles</b></summary>
<br />
<p align="center"><img src=".github/readme/v3/demo-teams.webp" alt="The demo's team picker: six teams and their 22 roles" width="860" /></p>
<p align="center"><sub>The 23rd role, Super Admin, runs the platform itself and is not part of the demo.</sub></p>
</details>

---

## The problem

<table>
  <tr>
    <td width="50%" valign="top">
      <h3>Factories run on information that arrives late and is typed twice.</h3>
      <p>A stopped line is reported at the end of the shift. The same style, PO and quantity are retyped into the booking, the plan, the invoice and the packing list. One figure that disagrees with the letter of credit, and the bank holds the payment.</p>
    </td>
    <td width="50%" valign="top">
      <h3>The sector is large, and barely digitised.</h3>
      <p><b>$39.3B</b> of garment exports in FY2024-25, about <b>81%</b> of everything Bangladesh exports.<br />
      <b>2,100+</b> active BGMEA factories.<br />
      <b>1.91 out of 5</b> for Industry 4.0 maturity.</p>
      <p><sub>Sources are on the website's <a href="https://bunonbrain.vercel.app/about#market">about page</a>.</sub></p>
    </td>
  </tr>
</table>

BunonBrain closes that gap with one loop, used by every module:

```mermaid
flowchart LR
    A["Connect<br/>records, mail, photos,<br/>sensors, cameras"] --> B["See<br/>status calculated<br/>from records"]
    B --> C["Check<br/>rules first,<br/>then AI"]
    C --> D["Decide<br/>an authorised<br/>person approves"]
    D --> E["Record<br/>append-only<br/>audit log"]
    E -.-> B
    classDef dark fill:#161616,stroke:#6b6b6b,color:#f4f4f2
    classDef lime fill:#CFDC5A,stroke:#CFDC5A,color:#0c0c0c
    class A,B,C,E dark
    class D lime
```

<p align="center"><sub>In every diagram here, lime marks the step where a person decides.</sub></p>

---

## All 21 features

★ marks the nine features shown in detail below.

| Production | Commercial | Live floor | People | Intelligence |
|---|---|---|---|---|
| ★ [Production planning](#01--production-planning) | ★ [Document automation](#03--document-automation) | ★ [Live floor monitoring](#05--live-factory-floor) | [Workforce & attendance](#the-other-twelve) | ★ [Ask BunonBrain](#07--ask-bunonbrain) |
| [Output & efficiency](#the-other-twelve) | ★ [LC & bank verification](#04--lc-and-bank-verification) | [Machine monitoring (IoT)](#the-other-twelve) | ★ [Medical centre](#06--medical-centre) | [Factory Brain](#the-other-twelve) |
| ★ [AI quality inspection](#02--ai-quality-inspection) | [Merchandising](#the-other-twelve) | [Camera AI & vision](#the-other-twelve) | [Compliance](#the-other-twelve) | ★ [Agents & approvals](#08--ai-agents-and-approvals) |
| ★ [Maintenance](#09--from-sensor-alert-to-repair) | [AI email inbox](#the-other-twelve) | | [Access control & audit](#the-other-twelve) | [Excel AI](#the-other-twelve) |
| | [Procurement, store & accounts](#the-other-twelve) | | | [Analytics & reports](#the-other-twelve) |

---

### 01 · Production planning

**Know by mid-shift which line will miss its target, and which order that puts at risk.**

<img src=".github/readme/v3/planning.webp" alt="Planning monitor: 742 of 975 pieces, three lines behind target and the progress of four orders" align="left" width="500" />

**What it does.** Splits orders over sewing lines, sets versioned targets, and publishes a daily plan after approval. The monitor then compares each line with that plan.

**How it is built.** Pure planning rules in the .NET application layer, tested without a database. Capacity comes from productive minutes, operators, efficiency and SMV. If an input is missing, it says which one instead of guessing.

**Connects to.** Output and efficiency, machine counters, merchandising, approvals.

<br clear="all" />

```mermaid
flowchart LR
    O["Buyer order<br/>+ style SMV"] --> L["Allocate<br/>to lines"] --> T["Targets and<br/>capacity check"] --> P["Plan<br/>approved"] --> M["Planned<br/>vs actual"] --> X["Exceptions and<br/>delivery risk"]
    classDef dark fill:#161616,stroke:#6b6b6b,color:#f4f4f2
    classDef lime fill:#CFDC5A,stroke:#CFDC5A,color:#0c0c0c
    class O,L,T,M,X dark
    class P lime
```

---

### 02 · AI quality inspection

**A photo becomes a located, explained defect. An inspector has the last word.**

<img src=".github/readme/v3/qc.webp" alt="A model prediction: a hole, 95% confidence, with its meaning, likely cause, recommended action and critical severity" align="right" width="440" />

**What it does.** Reads a garment photo or a live camera at the inspection table. For each defect it gives the position, what it sees, why it usually happens and what to do. The inspector accepts, corrects or rejects each finding.

**How it is built.** Uploads are identified by their bytes, never by file name. The vision provider is replaceable: a vision LLM or your own HTTP model. Defect rates and DHU use reviewed findings only.

**Connects to.** A major or critical defect alerts the QC officers and that line's supervisor at once.

<br clear="all" />

```mermaid
flowchart LR
    I["Garment photo<br/>or live camera"] --> V["Vision model<br/>defects + boxes"] --> R["Inspector<br/>reviews"] --> D["DHU and<br/>defect rates"]
    V -->|"major or critical"| N["Alert to QC and<br/>line supervisor"]
    classDef dark fill:#161616,stroke:#6b6b6b,color:#f4f4f2
    classDef lime fill:#CFDC5A,stroke:#CFDC5A,color:#0c0c0c
    class I,V,D,N dark
    class R lime
```

---

### 03 · Document automation

**71 factory document types across 12 departments, filled from records instead of retyped.**

<img src=".github/readme/v3/documents.webp" alt="The document list, with reports generated automatically from factory records" align="left" width="500" />

**What it does.** Generates reports from records on a schedule, calculates forms such as AQL, 4-point fabric scoring, costing and wages, and reads uploaded files.

**How it is built.** Rules read a file first. AI is asked only for fields that are still empty, and its values are checked against the text of the file. Every document is versioned and exports to PDF, Excel and Word.

**Connects to.** Every department: attendance, store, quality, merchandising, commercial and compliance.

<br clear="all" />

```mermaid
flowchart LR
    R["Factory records"] --> G["Generate<br/>and calculate"]
    U["Uploaded PDF,<br/>scan or Excel"] --> E["Rules read it,<br/>AI fills the gaps"]
    G --> C["Cross-checks"]
    E --> C --> A["Review and<br/>approval by risk"] --> F["Versioned file<br/>PDF · XLSX · DOCX"]
    classDef dark fill:#161616,stroke:#6b6b6b,color:#f4f4f2
    classDef lime fill:#CFDC5A,stroke:#CFDC5A,color:#0c0c0c
    class R,U,G,E,C,F dark
    class A lime
```

---

### 04 · LC and bank verification

**Catch the mismatch in the factory, while it can still be fixed.**

<p align="center"><img src=".github/readme/v3/lc.webp" alt="A sample invoice with four warnings: wrong currency against the LC, value over the LC limit, unit price different from the PO, and PO currency mismatch" width="100%" /></p>
<p align="center"><sub>A sample invoice with deliberate mistakes. It is in the wrong currency, over the LC's value with tolerance, and at a price the PO never agreed. All of it is flagged on save.</sub></p>

```mermaid
flowchart LR
    LC["Export LC<br/>+ accepted amendments"] --> K{"Checked against<br/>each other"}
    INV["Commercial invoice"] --> K
    PL["Packing list"] --> K
    PO["Buyer PO"] --> K
    SH["Shipment"] --> K
    K --> W["Warnings that name<br/>the document and figure"] --> P["Officer corrects<br/>or explains"] --> B["Bank<br/>submission"]
    classDef dark fill:#161616,stroke:#6b6b6b,color:#f4f4f2
    classDef lime fill:#CFDC5A,stroke:#CFDC5A,color:#0c0c0c
    class LC,INV,PL,PO,SH,K,W,B dark
    class P lime
```

| Check | What is compared |
|---|---|
| **Value** | All invoices drawn on the LC, against its value with tolerance |
| **Back-to-back LCs** | Their total, against the usual limit of 75% of the master LC |
| **Dates** | Shipment, expiry and presentation period, against the LC as amended |
| **Parties and currency** | Buyer and currency on the invoice, against the LC and the PO |
| **Supplier bills** | Three-way match: bill, purchase order and goods received |

These checks are fixed rules in code, so the same documents always give the same result.

---

### 05 · Live factory floor

**Every floor, line, camera and alert on one screen, updated as it happens.**

<table>
  <tr>
    <td width="50%"><img src=".github/readme/v3/floormap.webp" alt="Live floor map: three floors with people, machines, alerts and cameras; the sewing floor is marked Watch" /></td>
    <td width="50%"><img src=".github/readme/v3/monitoring.webp" alt="Monitoring room with events over time, alerts and a live event feed" /></td>
  </tr>
  <tr>
    <td valign="top"><sub><b>Floor map.</b> Each floor is marked OK, Watch or Act.</sub></td>
    <td valign="top"><sub><b>Monitoring room.</b> The events here come from the simulator, and the screen says so.</sub></td>
  </tr>
</table>

```mermaid
flowchart LR
    subgraph IN["Signals"]
        M["Machines<br/>MQTT · HTTP"]
        C["Cameras<br/>webcam · YOLO"]
        R["RFID readers"]
    end
    subgraph API["One event pipeline"]
        V["Validate device<br/>and time"] --> S["State, count<br/>or identity"] --> A["Alert rules"]
    end
    M --> V
    C --> V
    R --> V
    style IN fill:transparent,stroke:#8a8a8a,stroke-dasharray:4 4
    style API fill:transparent,stroke:#8a8a8a,stroke-dasharray:4 4
    A --> H["SignalR"] --> O["Operator acknowledges,<br/>escalates or resolves"]
    classDef dark fill:#161616,stroke:#6b6b6b,color:#f4f4f2
    classDef lime fill:#CFDC5A,stroke:#CFDC5A,color:#0c0c0c
    class M,C,R,V,S,A,H dark
    class O lime
```

**How it is built.** Every signal enters through the .NET API and is scoped by factory and line before it reaches a screen. Simulated data uses the same route as real devices, stays labelled, and is never added to real figures. **Connects to** machine monitoring, camera AI, attendance and maintenance.

---

### 06 · Medical centre

**A full factory clinic, private from management by design.**

<img src=".github/readme/v3/medical.webp" alt="Medical dashboard with active emergencies, appointments, medicine stock and emergency instructions in Bangla and English" align="right" width="500" />

**What it does.** Emergencies raised from the floor and answered live, visits with vital signs, prescriptions, medicine stock, checkup campaigns, hospital referrals and occupational injuries. Emergency steps are shown in Bangla and English.

**How it is built.** Three roles: Medical Admin, Doctor and Nurse. Clinical permissions are left out of the Factory Admin and Super Admin roles, and every opening of a record is logged.

**Connects to.** The worker register and the live alert channel. Management reports show counts, never names.

<br clear="all" />

```mermaid
flowchart LR
    F["Emergency<br/>or walk-in"] --> N["Nurse<br/>triage, vitals"] --> D["Doctor<br/>diagnoses,<br/>prescribes"] --> S["Medicine store<br/>first expiry, first out"]
    D --> H["Hospital referral"]
    D -.->|"counts only"| M["Management<br/>report"]
    classDef dark fill:#161616,stroke:#6b6b6b,color:#f4f4f2
    classDef lime fill:#CFDC5A,stroke:#CFDC5A,color:#0c0c0c
    class F,N,S,H,M dark
    class D lime
```

---

### 07 · Ask BunonBrain

**Ask the factory's own manuals. Get an answer with its page number.**

<img src=".github/readme/v3/ask.webp" alt="An answer about the 4-point fabric system, citing page 5 of the factory's quality manual and noting a likely typo in it" align="left" width="500" />

**What it does.** Answers from uploaded PDFs, including tables, charts, diagrams and scanned pages. In this real answer it also noticed that the manual's own ranges overlap.

**How it is built.** Tables become Markdown. A vision model describes each chart or scan, so the numbers inside pictures can be searched. Each company has its own store plus a shared library.

**Connects to.** AI agents, which consult the same documents. Details in [rag/README.md](rag/README.md).

<br clear="all" />

```mermaid
flowchart LR
    subgraph ING["When a PDF is added"]
        P["PDF"] --> T["Text and tables"]
        P --> V["Charts and scans<br/>read by a vision model"]
        T --> Q[("Qdrant<br/>one store per company")]
        V --> Q
    end
    subgraph ANS["When someone asks"]
        U["Question"] --> S["Find the best<br/>passages"] --> G["LLM writes<br/>the answer"] --> R["Answer + source page<br/>+ picture"]
    end
    Q --> S
    style ING fill:transparent,stroke:#8a8a8a,stroke-dasharray:4 4
    style ANS fill:transparent,stroke:#8a8a8a,stroke-dasharray:4 4
    classDef dark fill:#161616,stroke:#6b6b6b,color:#f4f4f2
    class P,T,V,Q,U,S,G,R dark
```

---

### 08 · AI agents and approvals

**Agents do the reading. People keep the authority.**

<table>
  <tr>
    <td width="50%"><img src=".github/readme/v3/agents.webp" alt="The agents page: line efficiency, maintenance and manager agents with their risk level and the data they read" /></td>
    <td width="50%"><img src=".github/readme/v3/approvals.webp" alt="The approval queue: an agent's recommendation with its reasoning and Approve and Reject buttons" /></td>
  </tr>
  <tr>
    <td valign="top"><sub><b>Agents.</b> Each one shows its risk level and which data it reads.</sub></td>
    <td valign="top"><sub><b>Approvals.</b> The reasoning sits next to the decision.</sub></td>
  </tr>
</table>

```mermaid
flowchart LR
    D["Company data<br/>+ documents"] --> A["Agent finding"] --> K{"Risk"}
    K -->|low| I["Saved as<br/>an insight"]
    K -->|"medium or high"| Q["Manager approves<br/>or rejects"]
    Q --> L["Audit log"]
    classDef dark fill:#161616,stroke:#6b6b6b,color:#f4f4f2
    classDef lime fill:#CFDC5A,stroke:#CFDC5A,color:#0c0c0c
    class D,A,K,I,L dark
    class Q lime
```

**How it is built.** An agent reads only its own company's data. High-risk decisions need a separate permission, and a rejection needs a reason. **Connects to** Ask, floor alerts, insights and Excel AI, whose proposed changes wait in the same queue.

---

### 09 · From sensor alert to repair

**A machine shakes. About a minute later, the repair steps from its manual are waiting for a manager.**

<img src=".github/readme/v3/maintenance.webp" alt="Approval details for machine MC-NG1-003: data from a real registered sensor, vibration 97.8 mm/s above the limit of 12, a recommendation to send a technician, and the manual pages that were read" align="right" width="500" />

**What it does.** When a machine reports high vibration, high temperature or an unexpected stop, the maintenance agent starts by itself. It looks up the cause in the factory's manuals and proposes what to check, in order, with the source page. Approving it creates a draft maintenance record for the technician to complete.

**How it is built.** One run per alert, a pause per machine and a daily limit keep the AI cost bounded. If no manual covers the fault, nothing is stored. The agent can't approve its own advice.

**Connects to.** Machine monitoring, Ask, approvals and the maintenance documents.

<br clear="all" />

```mermaid
flowchart LR
    S["Machine sensor,<br/>phone or simulator"] --> A["Alert<br/>over the limit"] --> G["Agent reads<br/>the manuals"] --> P["Manager approves<br/>or rejects"] --> W["Draft maintenance<br/>record"]
    classDef dark fill:#161616,stroke:#6b6b6b,color:#f4f4f2
    classDef lime fill:#CFDC5A,stroke:#CFDC5A,color:#0c0c0c
    class S,A,G,W dark
    class P lime
```

**Try it with a phone.** The `/sensor` page turns a phone into a registered vibration sensor. The alert in the picture came from a real phone being shaken, not from a machine. A phone gives an estimate and is not a calibrated instrument.

**What faster repairs could save.** In our simulation of a 96-machine factory, downtime falls by 24%, or by 14% if only the noticing gets faster. These are simulated results based on our own assumptions, not measurements from a factory: [method and assumptions](analysis/IMPACT.md).

---

### The other twelve

<table>
  <tr>
    <td width="33%" valign="top"><img src=".github/readme/v3/brain.webp" alt="Factory Brain: every module around one core" /><br /><b>Factory Brain</b><br /><sub>Senses, memory, thinking and actions of the plant as one map.</sub></td>
    <td width="33%" valign="top"><img src=".github/readme/v3/production.webp" alt="Planned and actual output by date and by line" /><br /><b>Output & efficiency</b><br /><sub>Planned and actual pieces by day, line and shift.</sub></td>
    <td width="33%" valign="top"><img src=".github/readme/v3/merch.webp" alt="Merchandising milestones and deadlines" /><br /><b>Merchandising</b><br /><sub>Buyer milestones, overdue dates and missing papers.</sub></td>
  </tr>
</table>

| Feature | Takes in | Does | Gives back |
|---|---|---|---|
| **Output & efficiency** | Hourly output, typed or imported | Compares with plan and SMV | Line efficiency, OEE, WIP, bottlenecks, balancing proposals |
| **Machine monitoring (IoT)** | Telemetry over MQTT or HTTP, also from a phone | Derives machine state, counts pieces | Running, idle, stopped or error; downtime; alerts over a limit |
| **Merchandising** | POs, tech packs, spec sheets | Extracts values with their quoted source | Milestones and conflicts between documents |
| **AI email inbox** | Factory mailboxes over IMAP | Turns attachments into draft documents | Reply drafts, which a person sends |
| **Procurement, store & accounts** | Purchase orders, goods received, bills | Three-way match, stock ledger | Payment warnings, reorder levels |
| **Compliance** | Licences, audits, fire drills, training | Tracks expiry dates | Reminders 30, 15 and 7 days ahead |
| **Camera AI & computer vision** | Webcam frames or camera streams | Vision model, or YOLO + ByteTrack | People, helmets, vests and possible incidents |
| **Factory Brain** | Activity from every module | Links it into one graph | What feeds what, and what is live |
| **Workforce & attendance** | RFID reads, shifts, leave | Applies shift and overtime rules | Attendance, approvals, wage-rule checks |
| **Excel AI** | Factory data or an uploaded workbook | Calculates with tested tools, not free text | Tables, scenarios, changes sent for approval |
| **Analytics & reports** | All recorded activity | Calculates with stated definitions | Daily, weekly and monthly CSV and PDF |
| **Access control & audit** | Every request | Checks 125 permissions, factory and line | A scoped answer and a permanent record |

---

## Architecture

<p align="center"><img src=".github/readme/v3/architecture.webp" alt="Four layers: sources, the access gate, the ASP.NET Core API with eight module groups, and data and AI" width="100%" /></p>
<p align="center"><sub>Every source passes the same gate. The API owns the data. AI is called from the servers, never from the browser.</sub></p>

### Where it runs

```mermaid
flowchart LR
    U["Browser"] --> W["Vercel<br/>Next.js 15"]
    W -->|"/api · /hubs"| A["Render<br/>ASP.NET Core 10"]
    A --> D[("Supabase<br/>PostgreSQL + pgvector")]
    A --> R["Render<br/>RAG service"]
    A -.->|"optional"| P["AI provider"]
    R -.-> P
    classDef dark fill:#161616,stroke:#6b6b6b,color:#f4f4f2
    class U,W,A,D,R,P dark
```

- **One front door.** The browser talks only to the website, which forwards `/api/*` and `/hubs/*`.
- **AI is optional.** Without a provider key, the assistant and agents switch to clearly labelled demo answers.
- **Factories stay apart.** A record outside your factories answers 404, so its existence isn't revealed.

---

## Designed to be trusted

<table>
  <tr>
    <td width="33%" valign="top"><b>People decide</b><br /><sub>Models recommend. An authorised person approves, and the decision is recorded.</sub></td>
    <td width="33%" valign="top"><b>No face recognition</b><br /><sub>Identity comes from an RFID card at an assigned workstation. Unclear cases go to manual review.</sub></td>
    <td width="33%" valign="top"><b>Health stays private</b><br /><sub>Only medical roles open clinical records. Every opening is logged.</sub></td>
  </tr>
  <tr>
    <td valign="top"><b>Numbers you can trace</b><br /><sub>Figures are calculated from records. Missing inputs are named, never filled in.</sub></td>
    <td valign="top"><b>Simulation is labelled</b><br /><sub>Simulated events are marked and kept out of real totals.</sub></td>
    <td valign="top"><b>History can't be edited</b><br /><sub>Decisions go to an append-only audit log.</sub></td>
  </tr>
</table>

---

## Technology

| Layer | Built with | Responsible for |
|---|---|---|
| **Interface** | ![Next.js](https://img.shields.io/badge/Next.js-161616?logo=nextdotjs) ![TypeScript](https://img.shields.io/badge/TypeScript-161616?logo=typescript) ![Tailwind CSS](https://img.shields.io/badge/Tailwind-161616?logo=tailwindcss) ![Three.js](https://img.shields.io/badge/Three.js-161616?logo=threedotjs) | Website and app, a menu per role, charts (Recharts), graphs (React Flow) |
| **Core API** | ![.NET](https://img.shields.io/badge/ASP.NET_Core_10-161616?logo=dotnet) ![EF Core](https://img.shields.io/badge/EF_Core-161616?logo=dotnet) ![SignalR](https://img.shields.io/badge/SignalR-161616?logo=dotnet) | Business rules, permissions, documents, audit, live updates |
| **Data** | ![PostgreSQL](https://img.shields.io/badge/PostgreSQL-161616?logo=postgresql) ![Supabase](https://img.shields.io/badge/Supabase-161616?logo=supabase) ![Qdrant](https://img.shields.io/badge/Qdrant-161616?logo=qdrant) | System of record; document vectors for search |
| **AI** | ![LangChain](https://img.shields.io/badge/LangChain-161616?logo=langchain) ![OpenAI](https://img.shields.io/badge/OpenAI-161616) ![Gemini](https://img.shields.io/badge/Gemini-161616?logo=googlegemini) ![Anthropic](https://img.shields.io/badge/Anthropic-161616?logo=anthropic) | Answers, agents, reading files, defect detection |
| **Vision** | ![Python](https://img.shields.io/badge/Python-161616?logo=python) ![PyTorch](https://img.shields.io/badge/PyTorch-161616?logo=pytorch) ![FastAPI](https://img.shields.io/badge/FastAPI-161616?logo=fastapi) ![OpenCV](https://img.shields.io/badge/OpenCV-161616?logo=opencv) | Person detection (YOLO), tracking (ByteTrack), work zones |
| **Devices** | ![MQTT](https://img.shields.io/badge/MQTT-161616?logo=mqtt) ![ESP32](https://img.shields.io/badge/ESP32-161616?logo=espressif) | Machine state, piece counts, device health |
| **Delivery** | ![Vercel](https://img.shields.io/badge/Vercel-161616?logo=vercel) ![Render](https://img.shields.io/badge/Render-161616?logo=render) ![Docker](https://img.shields.io/badge/Docker-161616?logo=docker) ![Playwright](https://img.shields.io/badge/Playwright-161616) | Hosting, containers, browser tests |

---

## Engineering quality

| | |
|---|---|
| **3,400+ backend tests** | xUnit, with database tests on a real PostgreSQL + pgvector container |
| **Every role, every route** | An access matrix checks who may call each endpoint |
| **Browser tests** | Playwright on a disposable stack, plus a RAG golden-set evaluation |
| **No paid calls in tests** | Every outbound call is intercepted or faked |
| **Secure defaults** | Content Security Policy, rate limits, encrypted AI keys and mailbox passwords |

---

## Run it locally

The website and the API are enough to start. The two Python services are optional.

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

Details: [rag/README.md](rag/README.md)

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
<summary><b>Configuration reference</b></summary>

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
- **Maintenance agent:** `AGENT_AUTO_RUN_ENABLED=true` lets machine alerts start it (off by default, because every
  run is a paid model call). `AGENT_AUTO_RUN_MAX_PER_DAY` (default 20, all companies together) and
  `AGENT_AUTO_RUN_COOLDOWN_MINUTES` (default 30, per machine) limit it.

</details>

<details>
<summary><b>API overview</b></summary>

| Route | Purpose |
|---|---|
| `/api/auth/{login,refresh,logout,me}` | Cookie / JWT authentication |
| `/api/auth/judge` | The public demo: open the sample company as a role |
| `/api/auth/demo/*` | The separate sample-data demo, when a server has it enabled |
| `/api/ask` | Ask a question (multimodal RAG + LLM); sources carry their kind and picture link |
| `/api/ask/images/{store}/{assetId}` | The picture behind a cited chart, diagram or scanned page |
| `/api/agents`, `/api/agents/{id}/working`, `/api/agents/{id}/run` | Agents per company: list, how each works (live readings + question + history), run |
| `/api/ask/conversations?q&from&to&before&limit` | Your saved chats (all are kept until you delete them) |
| `/api/approvals?status&q&risk&agentId&from&to&page&limit`, `/api/approvals/{id}/{approve,reject}` | Approval queue by risk, and its history |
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
<summary><b>Tests and scripts</b></summary>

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

Impact simulation, from the repo root:

```bash
python analysis/impact_simulation.py
```

Python RAG tests, from `rag/`:

```bash
pip install -r requirements-dev.txt
python -m pytest -q
```

</details>

<details>
<summary><b>Docker</b></summary>

```bash
docker build -f BunonBrain.Backend/BunonBrain.Api/Dockerfile -t bunonbrain-api:dev .
docker run -p 8080:8080 -e BUNONBRAIN_DB="..." -e JWT_SIGNING_KEY="..." bunonbrain-api:dev
```

The container listens on port 8080 in Production mode. No secrets are baked into the image.

</details>

---

## Deployment

| Service | URL | Hosting |
|---|---|---|
| Website & app | https://bunonbrain.vercel.app | Vercel |
| Interactive demo | https://bunonbrain.vercel.app/explore-demo | Vercel, on the production API |
| API | https://bunonbrain-api-8792.onrender.com (`GET /health`) | Render Starter, Singapore, always on |
| RAG service | https://bunonbrain-rag.onrender.com (`GET /health`) | Render free plan (sleeps when idle) |
| Databases | Production and demo PostgreSQL | Supabase |

- Merging to `main` deploys automatically; the API applies pending database migrations on startup.
- The website's `NEXT_PUBLIC_API_URL` and `DOTNET_API_URL` are built in, so after changing them
  redeploy without the build cache.
- The API keeps uploaded files on a 1 GB disk at `/app/App_Data`. Keep `AI_SETTINGS_ENCRYPTION_KEY`
  unchanged: stored AI keys and mailbox passwords are encrypted with it.
- Render services are described in [`render.yaml`](render.yaml).

---

## Project structure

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
├── analysis/                       simulation of faster breakdown response, with its assumptions
├── ml/                             remaining-life experiment on NASA engine data (not used by the app)
├── .github/readme/                 the README images
└── render.yaml                     Render services
```

---

<div align="center">

<img src=".github/readme/v3/mark.webp" alt="" width="56" />

**BunonBrain** · built by **TEAM DIAMONDS**

[Website](https://bunonbrain.vercel.app) · [Live demo](https://bunonbrain.vercel.app/explore-demo) · [MIT License](LICENSE)

<sub>Screenshots show the running application with sample companies. Team photos in the demo are from Pexels.</sub>

</div>
