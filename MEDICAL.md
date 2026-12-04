# Medical & worker healthcare

The factory medical centre in BunonBrain covers the following:
- emergencies with live alerts
- walk-in visits and consultations
- prescriptions and the medicine store
- appointments and follow-ups
- health checkup campaigns
- hospital referrals
- medical documents
- health awareness (Bangla first)
- occupational health
- healthcare complaints and welfare requests
- anonymised reports
- a worker's own health page

Clinical data is private by design:
- Only medical staff read clinical records.
- Every opening and change is written to an append-only access log.
- Management sees counts, never people.

**Where the code lives**
- Domain: `BunonBrain.Domain/Entities/Medical.cs`
- Rules (vocabularies, transitions, vital-sign checks, suppression, document types): `BunonBrain.Application/Medical/MedicalRules.cs`
- Contracts (DTOs and service interfaces): `BunonBrain.Application/Abstractions/Medical.cs`
- Services: `BunonBrain.Infrastructure/Medical/*`
  - care (profiles, visits, prescriptions, appointments, follow-ups, self)
  - emergency (emergencies, hospitals, referrals)
  - pharmacy, checkups, documents (PDF), welfare (awareness, complaints, occupational)
  - insight (dashboard, reports, access log, settings, AI drafts)
  - the reminder worker
- API: `BunonBrain.Api/Controllers/MedicalControllers.cs` (114 endpoints under `/api/medical`)
- Live channel: SignalR hub `/hubs/medical` (`BunonBrain.Api/Hubs/MedicalHub.cs`)
- UI:
  - pages: `frontend/src/app/app/medical/*` and `frontend/src/app/app/me/health`
  - components: `frontend/src/components/medical/*`
  - API client and types: `frontend/src/lib/medical.ts`
  - hub hook: `frontend/src/lib/useMedicalHub.ts`
- Migration: `20261204113822_AddMedicalModule`. It is additive: 29 tables prefixed `med_`, plus the `medical_ref_seq` sequence.
- Demo data: `BunonBrain.Infrastructure/Demo/DemoSeeder.Medical.cs`

## 1. Roles

Eight factory-scoped roles were added. None of them is a platform role.

| Role | What they do |
|---|---|
| Medical Admin | Settings, medicine store, appointments, checkup campaigns, referrals, complaints, awareness, occupational health, document approval, the access log. Reads records; makes no clinical decisions. |
| Medical Officer | A registered physician: consultations, diagnoses, prescriptions, checkup reviews, referrals, occupational health, document approval |
| Doctor | Consultations, diagnoses, prescriptions, checkup reviews, referral decisions, document approval |
| Nurse | Registers visits, takes vital signs, first aid, emergency response, appointments, checkup measurements, dispensing. Neither diagnoses nor prescribes. |
| Medical Store Officer | Medicine catalogue, batches, receiving, adjustments, expiry, dispensing. Sees *what* was prescribed, never *why*. |
| Welfare Officer | Complaints, medical and welfare assistance requests, anonymous feedback, appointment arrangements, awareness. No clinical records. |
| Health & Safety Officer | Injuries, accidents, heat, chemical, noise and dust exposure, strain, corrective actions, safety awareness. No clinical records. |
| External Referral Coordinator | Hospital directory, transport and escort, hospital visit and outcome, follow-up. Sees the referral, not the full record. |

There are 20 permissions (`medical.*`). Thirteen are marked **health-private** (`PermissionDefinition.HealthPrivate`):
- records view and manage, clinical decide, prescribe
- appointments, emergency respond, dispense, checkups, referrals
- documents approve, occupational, complaints, access log

Super Admin and Factory Admin inherit every permission *except* these. They get only:
- `medical.view`, `medical.reports.view`, `medical.emergency.report`
- pharmacy view and manage, awareness, settings

So an administrator does not see clinical records automatically. Clinical access is granted only by giving someone a medical role.

Other roles:

| Role | Medical access |
|---|---|
| Factory Manager | Dashboard counts, anonymised reports, report an emergency |
| Compliance Officer, Management Viewer | Dashboard counts, anonymised reports |
| Production Supervisor, HR Officer, Security Officer | Report an emergency only. HR never sees diagnoses or prescriptions; supervisors never see medical records. |
| Worker | `/app/me/health` (their own data, see §4) |

## 2. Rules the server enforces

**Factory scope.** Every query and write is limited to the caller's factories. A record in another factory reads as "not found".

**The access log.** `med_audit_log` is append-only. The following are all recorded with actor, role, worker, state change and trace id:
- opening a profile, visit, prescription, referral or document
- every state change

Medical Admins read it under Settings → Access log.

**Separation inside the medical team:**
- **Diagnosis and completion:** only `medical.clinical.decide` (doctor, medical officer) writes a diagnosis or completes a visit.
- **Finalising:** only `medical.prescribe` finalises a prescription. A nurse may draft one.
- **Dispensing:**
  - Dispensing needs `medical.pharmacy.dispense`, and only against a *finalised* prescription.
  - Batches are picked first-expiry-first-out; expired batches are never used.
  - The dispenser sees the medicines, not the diagnosis.
- **Allergies:** finalising a prescription whose medicine names match the worker's recorded allergies is refused (`allergy_warning`). It goes through only if the prescriber confirms the warning, and the confirmation is logged.
- **Checkup results:** reviews are decided by a doctor or medical officer.

**State machines (`MedicalRules`).**
- Visit: REGISTERED → ASSESSED → IN_CONSULTATION → COMPLETED, or CANCELLED. A worker has at most one open visit.
- Emergency: REPORTED → ACKNOWLEDGED → RESPONDING → ON_SCENE → TREATED_ON_SITE → TRANSFERRED, then CLOSED or CANCELLED. Closing needs a severity, a recorded response and a closure note.
- Referral: REQUESTED → ARRANGED → AT_HOSPITAL → ADMITTED → RETURNED → CLOSED, or CANCELLED. Closing needs the outcome.
- Checkup campaign: PLANNED → IN_PROGRESS → COMPLETED, or CANCELLED.
  - It can't start without workers.
  - It can't complete while measured records still wait for a review.
- Complaint: SUBMITTED → ASSIGNED → INVESTIGATING → RESOLVED → CLOSED. A resolved complaint can be reopened. Resolving needs the resolution. Escalation goes up to 3 levels.
- Occupational incident: REPORTED → INVESTIGATING → ACTION_PLANNED → CLOSED. A closed incident can be reopened.

**Data checks.**
- Vital signs are range-checked, and diastolic must be below systolic.
- Expired stock can't be received.
- Dates for follow-ups and appointments can't be in the past.
- Optimistic concurrency uses `xmin` / `expectedVersion`.

**Anonymised reporting.** Dashboard and report groups smaller than 3 people are folded into "Other (small groups)" or dropped (`MedicalRules.Suppress`). No names, diagnoses or prescriptions appear in aggregate views.

**AI is administrative only.** It drafts a visit summary for the clinician to edit, and Bangla and English awareness content. It never diagnoses, prescribes or decides fitness for work or employment. Drafts are clearly labelled and saved only by a person. AI is off when no provider is configured.

## 3. Workflows

**Emergency**
1. A supervisor, HR, security, a worker (`/app/me/health`) or anyone with `medical.emergency.report` raises an emergency. It needs a type and location, plus a worker or a description of the person.
2. The medical team gets it live on the hub and the dashboard; a toast appears on every medical page.
3. A responder acknowledges it, moves it through the response, records first aid and severity, and adds notes.
4. The responder can open a visit or refer to a hospital (the emergency becomes TRANSFERRED).
5. The responder closes it with a note and an optional follow-up.

The page shows the factory's **manual fallback procedure** (Settings) whenever the live connection is down. It is also shown on every emergency.

**Visit**
1. The nurse registers the visit (walk-in, appointment check-in, emergency or follow-up) and records vitals and triage. Urgent and emergency triage notifies the doctors.
2. The doctor consults and writes notes, diagnosis and plan.
3. The doctor completes the visit with an outcome: returned to work, rest at the centre, sent home, referred or other. An optional follow-up date creates a follow-up.
4. A prescription and a referral can be started from the visit.

**Prescription → dispensing**
1. The doctor drafts the prescription from the catalogue, or as free text for medicine not stocked.
2. The doctor finalises it; the dispensers are notified.
3. The store dispenses all or part of it, first-expiry-first-out.

The prescription prints from the browser and is also available as a PDF document.

**Medicine store**
- Catalogue, batches, receipts, adjustments (in, out, expired write-off), and a ledger of every movement.
- Low-stock and expiry alerts, inside the window set in Settings. The reminder worker notifies the store daily.

**Appointments and follow-ups**
- The staff books an appointment, or a worker requests one from their own page.
- Booking checks the clinician's time for clashes.
- At check-in the appointment becomes a visit; a missed one is marked no-show.
- Follow-ups come from visits, checkups, emergencies and referrals, or are created by hand. Due and overdue follow-ups are reminded daily.

**Health checkups**
1. Plan a campaign.
2. Add workers by department, line or name.
3. Start the campaign.
4. The nurse measures (BP, pulse, temperature, height and weight with BMI, vision, haemoglobin, blood sugar) or marks the worker absent.
5. A doctor reviews each record: normal, needs follow-up or refer. Anything other than normal needs a follow-up date.
6. A checkup report PDF is available.

**Referrals**
- Created from a visit, an emergency or directly by a clinician.
- The coordinator arranges transport, escort and the appointment, then records the hospital visit, findings and outcome, and attaches discharge papers.
- The referral form is available as a PDF.

**Documents**

There are 12 types:
- visit register, consultation summary, prescription, first-aid register
- accident report, referral form, checkup report, medicine distribution register
- monthly report, follow-up register, awareness campaign report
- uploaded attachment

Each type is built from records and rendered to PDF. Each has revisions, regeneration and submit → approve or return by `medical.documents.approve`. Each opening is logged.

**Awareness.** Bangla-first content (Bangla title and body required, English optional), plus sessions with attendance by department or person, feedback and a session report.

**Complaints and welfare.**
- Complaints come from workers (optionally anonymous) or are recorded by the welfare officer.
- The welfare officer assigns, changes status, escalates and adds notes.
- The worker rates the resolution.

**Occupational health.**
- Injuries, accidents and exposures, each with body part, severity, days lost, exposure level and root cause.
- Corrective actions with owner and due date.
- Links to the emergency and the visit.
- Anonymised trends by kind, department and month.

## 4. The worker's own page (`/app/me/health`)

The page is Bangla first. Workers can:
- raise an emergency for themselves
- request or cancel an appointment
- see their prescriptions: medicines and how to take them, **without the diagnosis**
- see their follow-ups
- send a complaint or request, optionally anonymous
- rate resolved complaints and attended sessions
- read published awareness tips

The page also shows the manual emergency procedure. Only a worker profile linked to the signed-in user is used.

## 5. Frontend

The sidebar's **Medical centre** group is filtered by permission, and the page gate uses the same permissions as the API. The routes under `/app/medical`:

| Route | Contents |
|---|---|
| `/` | Dashboard |
| `/emergencies`, `/[id]` | Emergencies (`?report=1` opens the report form) |
| `/visits`, `/[id]` | Visits |
| `/workers`, `/[id]` | Medical profiles, consent and history |
| `/appointments` | Appointments and follow-ups, as tabs |
| `/prescriptions`, `/[id]` | Prescriptions |
| `/pharmacy` | Catalogue, batches, dispensing queue, alerts, ledger and dispensed, as tabs |
| `/checkups`, `/[id]` | Checkup campaigns |
| `/referrals`, `/[id]` | Referrals and the hospital directory |
| `/documents`, `/[id]` | Medical documents |
| `/awareness`, `/awareness/sessions/[id]` | Awareness content and sessions |
| `/occupational`, `/[id]` | Occupational incidents and trends |
| `/complaints`, `/[id]` | Complaints and requests |
| `/reports` | Anonymised reports |
| `/settings` | Settings and the access log |

Workers use `/app/me/health`. Medical staff with `medical.emergency.respond` keep a live hub connection. The connection reconnects by itself, and the page shows when it is down.

## 6. Demo data

The demo seeds the medical centre through the services, acting as the medical demo accounts (baseline version 2):
- **Setup:**
  - 4 fictional hospitals with placeholder phone numbers
  - settings with a Bangla and English manual procedure
  - 12 medicines with batches, one expiring inside the alert window and one below minimum stock, plus one adjustment
- **Clinic:**
  - medical profiles (one with a penicillin allergy) and consents
  - 6 visits: completed, in consultation, referred and waiting
  - 2 finalised prescriptions, one dispensed and one in the queue
  - a referral with transport arranged
  - a booked appointment and one requested by the demo worker
- **Emergencies:** 3: one closed, one transferred to the burn centre, one acknowledged and still active.
- **Checkups:**
  - a running blood-pressure campaign for line 1, with measured, absent and reviewed records and one follow-up
  - a planned anaemia campaign
- **Awareness, complaints and occupational health:**
  - 5 Bangla-first awareness items; a session held today with attendance and feedback, and a planned one
  - 3 complaints: the demo worker's own, under investigation; a resolved welfare request; anonymous thanks
  - 3 occupational incidents: heat exposure with corrective actions, an injury and a near miss

Each part looks up what exists first and is skipped with a warning if it fails, so the rest of the demo still starts.

## 7. Tests

`BunonBrain.Api.Tests`:
- `MedicalUnitTests`: rules, transitions, vitals, suppression and allergy matching
- the endpoint access matrix: every medical endpoint against every role
- the role matrix, including that admins don't inherit health-private permissions
- `DbDemoTests`: demo baseline counts, including the medical data. These need Docker.

## 8. Known limitations

- Visits, emergencies and prescriptions in the demo are created at seed time. There is no backdated history yet, so the reports have only today's and this month's data.
- Uploaded attachments go to a separate medical file store (`MedicalFileStore`), which checks the extension and size. There is no antivirus scan.
- No SMS or phone call for emergencies; alerts are in-app (hub and notifications).
- No direct integration with hospital systems; referral details are entered by the coordinator.
- AI drafts need a configured provider (Settings → AI).
