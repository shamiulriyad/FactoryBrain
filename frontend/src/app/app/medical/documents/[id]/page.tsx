"use client";

// One medical document: revisions (open any, audited), regenerate a draft or
// returned document from the current records, submit for approval, approve
// or return (never your own), and the history.

import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { ExternalLink } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { DataTable } from "@/components/analytics/shared";
import { Loaded } from "@/components/documents/shared";
import { Facts, MED, StatusBadge, TextPrompt, WorkerCell, fmtDay, fmtTime, useAction } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { P } from "@/lib/access";
import { label, medApi, type MedDocumentDetail } from "@/lib/medical";

const DOC_PERMS = [P.MedicalRecordsView, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove];

const SOURCE_HREF: Record<string, string> = {
  VISIT: "visits", PRESCRIPTION: "prescriptions", REFERRAL: "referrals", OCCUPATIONAL: "occupational", CAMPAIGN: "checkups", AWARENESS: "awareness/sessions", EMERGENCY: "emergencies"
};

export default function MedicalDocumentPage() {
  return (
    <RequirePermission perms={DOC_PERMS} what="Medical documents">
      <Doc />
    </RequirePermission>
  );
}

function Doc() {
  const { id } = useParams<{ id: string }>();
  const res = useResource<MedDocumentDetail>(medApi.documentPath(id));
  const { busy, run } = useAction();
  const [reject, setReject] = useState(false);
  const apply = (d: MedDocumentDetail | null) => { if (d) { res.setData(d); setReject(false); } };
  return (
    <div className="page" data-testid="medical-document">
      <Loaded res={res} rows={6}>
        {(d) => {
          const doc = d.document;
          const src = doc.sourceType && doc.sourceId && SOURCE_HREF[doc.sourceType] ? `${MED}/${SOURCE_HREF[doc.sourceType]}/${doc.sourceId}` : null;
          return (
            <>
              <PageHeader eyebrow={<Link className="hover:underline" href={`${MED}/documents`}>Medical documents</Link>} title={doc.title} description={<span className="font-mono">{doc.reference} · {doc.kindName}</span>}
                meta={<StatusBadge code={doc.status} testId="doc-status" />}
                actions={
                  <>
                    <Button variant="primary" iconLeft={<ExternalLink size={13} />} disabled={busy !== null} onClick={() => void run("open", () => medApi.openDocument(doc.id))} data-testid="doc-open">Open PDF</Button>
                    {d.can.regenerate && <Button disabled={busy !== null} onClick={async () => apply(await run("re", () => medApi.regenerate(doc.id), "New revision generated"))}>Regenerate</Button>}
                    {d.can.submit && <Button disabled={busy !== null} onClick={async () => apply(await run("sub", () => medApi.submitDocument(doc.id), "Submitted for approval"))} data-testid="doc-submit">Submit</Button>}
                    {d.can.approve && <Button variant="success" disabled={busy !== null} onClick={async () => apply(await run("ap", () => medApi.decideDocument(doc.id, true), "Approved"))} data-testid="doc-approve">Approve</Button>}
                    {d.can.approve && <Button variant="ghost" onClick={() => setReject(true)}>Return</Button>}
                  </>
                } />
              {doc.status === "REJECTED" && d.decisionNote && <Callout tone="warning" title="Returned">{d.decisionNote}</Callout>}
              <div className="grid gap-4 lg:grid-cols-3 mt-3">
                <Panel title="Details" className="lg:col-span-2">
                  <Facts items={[
                    ["Worker", doc.worker ? <WorkerCell key="w" worker={doc.worker} /> : null], ["Period", doc.periodFrom ? `${fmtDay(doc.periodFrom)} – ${fmtDay(doc.periodTo)}` : null],
                    ["Made from", src ? <Link className="hover:underline" href={src}>{label(doc.sourceType)}</Link> : doc.sourceType ? label(doc.sourceType) : null],
                    ["Created", `${fmtTime(doc.createdAt)} · ${doc.createdByEmail}`], ["Decided", doc.decidedAt ? `${fmtTime(doc.decidedAt)} · ${doc.decidedByEmail}` : null], ["Revision", doc.currentRevision]
                  ]} />
                </Panel>
                <Panel title="History" testId="doc-history">
                  <ol className="space-y-1.5 text-caption">
                    {d.history.map((h, i) => (
                      <li key={i}><span className="text-fg-tertiary">{fmtTime(h.at)}</span> · {label(h.action.replace(/\./g, "_"))}{h.toState ? <> → <StatusBadge code={h.toState} /></> : null}<span className="block text-fg-tertiary">{h.actorEmail}{h.detail ? ` · ${h.detail}` : ""}</span></li>
                    ))}
                  </ol>
                </Panel>
              </div>
              <Panel title="Revisions" flush className="mt-4">
                <DataTable columns={["#", "File", "Size", "Created", "Note", ""]} empty="No file."
                  rows={d.revisions.map((r) => [r.number, r.fileName, `${Math.max(1, Math.round(r.sizeBytes / 1024))} KB`, `${fmtTime(r.createdAt)} · ${r.createdByEmail}`, r.note,
                    <Button key="o" size="sm" variant="ghost" disabled={busy !== null} onClick={() => void run("o", () => medApi.openDocument(doc.id, r.number))}>Open</Button>])} />
              </Panel>
              <TextPrompt open={reject} title="Return the document" description="Say what must change. The author can regenerate and submit again." fieldLabel="What must change" confirmLabel="Return" tone="danger" busy={busy !== null}
                onClose={() => setReject(false)} onConfirm={async (t) => apply(await run("rej", () => medApi.decideDocument(doc.id, false, t), "Returned to the author"))} />
            </>
          );
        }}
      </Loaded>
    </div>
  );
}
