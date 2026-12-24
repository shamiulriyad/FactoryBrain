"use client";

// Health awareness: Bangla-first education content (published content shows
// on workers' "My health" page) and awareness sessions with attendance and
// feedback. The AI can draft content in Bangla; staff check and edit it.

import Link from "next/link";
import { useState } from "react";
import { useRouter } from "next/navigation";
import { Plus, Sparkles } from "lucide-react";
import { HistoryRange, type Range } from "@/components/history/HistoryRange";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Badge } from "@/components/ui/Badge";
import { Callout } from "@/components/ui/Callout";
import { Field, FilterSelect, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Tabs } from "@/components/ui/Tabs";
import { DataTable } from "@/components/analytics/shared";
import { Loaded } from "@/components/documents/shared";
import { MED, NoFactory, Options, StatusBadge, fmtDay, fmtTime, todayDhaka, useAction, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { AWARENESS_CATEGORIES, label, medApi, type MedAwarenessContent, type MedAwarenessSession, type MedOrg } from "@/lib/medical";

const BASE = `${MED}/awareness`;
type Tab = "sessions" | "content";

export default function AwarenessPage() {
  return (
    <RequirePermission perms={["medical.awareness.manage"]} what="Health awareness">
      <Awareness />
    </RequirePermission>
  );
}

function Awareness() {
  const s = useMedScope(BASE);
  const tab = (s.q.get("tab") || "sessions") as Tab;
  return (
    <div className="page" data-testid="medical-awareness">
      <PageHeader eyebrow="Medical centre" title="Health awareness" description="Bangla-first health education and awareness sessions on the floor." actions={s.picker} />
      <Tabs<Tab> label="Section" value={tab} onChange={(v) => s.q.set({ tab: v })} items={[{ id: "sessions", label: "Sessions" }, { id: "content", label: "Content", testId: "tab-content" }]} />
      <div className="mt-3">{s.noFactory ? <NoFactory /> : s.ready && (tab === "sessions" ? <Sessions factoryId={s.factoryId} /> : <Content factoryId={s.factoryId} />)}</div>
    </div>
  );
}

function Sessions({ factoryId }: { factoryId: string }) {
  const router = useRouter();
  const [range, setRange] = useState<Range>({ from: "", to: "" });
  const list = useResource<MedAwarenessSession[]>(medApi.sessionsPath({ factoryId, ...range }));
  const content = useResource<MedAwarenessContent[]>(medApi.contentPath({ factoryId }));
  const [open, setOpen] = useState(false);
  const org = useResource<MedOrg>(open ? medApi.orgPath(factoryId) : null);
  const { busy, run } = useAction();
  const [f, setF] = useState({ title: "", category: "HYGIENE", contentId: "", sessionDate: todayDhaka(), location: "", facilitator: "", targetDepartmentId: "", notes: "" });
  return (
    <Panel flush title="Sessions" right={<Button size="sm" variant="primary" iconLeft={<Plus size={13} />} onClick={() => setOpen(true)} data-testid="session-new">New session</Button>}>
      <div className="p-3 border-b border-border-subtle"><HistoryRange from={range.from} to={range.to} onChange={setRange} label="Session date" testId="sessions-range" ahead /></div>
      <Loaded res={list}>
        {(rows) => (
          <DataTable testId="session-table" columns={["Date", "Session", "Topic", "Department", "Status", "Attended", "Rating"]} empty={range.from || range.to ? "No session in this period." : "No session yet."}
            rows={rows.map((x) => [fmtDay(x.sessionDate), <Link key="t" className="hover:underline font-medium" href={`${BASE}/sessions/${x.id}`}>{x.title}</Link>, label(x.category), x.targetDepartment ?? "All",
              <StatusBadge key="s" code={x.status} />, `${x.attended}/${x.participants}`, x.averageRating != null ? `${x.averageRating.toFixed(1)} / 5` : null])} />
        )}
      </Loaded>
      <Modal open={open} onClose={() => setOpen(false)} title="New awareness session" locked={busy !== null} testId="session-dialog"
        footer={<><Button variant="ghost" onClick={() => setOpen(false)}>Cancel</Button><Button variant="primary" disabled={busy !== null || !f.title.trim() || !f.sessionDate} data-testid="session-save"
          onClick={async () => {
            const d = await run("s", () => medApi.saveSession(null, { factoryId, title: f.title, category: f.category, contentId: f.contentId || null, sessionDate: f.sessionDate, location: f.location || null,
              facilitator: f.facilitator || null, targetDepartmentId: f.targetDepartmentId || null, notes: f.notes || null }), "Session planned");
            if (d) router.push(`${BASE}/sessions/${d.campaign.id}`);
          }}>Plan session</Button></>}>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Title" className="sm:col-span-2">{({ id }) => <Input id={id} value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} maxLength={200} data-testid="session-title" />}</Field>
          <Field label="Topic">{({ id }) => <Select id={id} value={f.category} onChange={(e) => setF({ ...f, category: e.target.value })}><Options values={AWARENESS_CATEGORIES} /></Select>}</Field>
          <Field label="Content (optional)">{({ id }) => <Select id={id} value={f.contentId} onChange={(e) => setF({ ...f, contentId: e.target.value })}><option value="">—</option>{content.data?.map((c) => <option key={c.id} value={c.id}>{c.titleBn}</option>)}</Select>}</Field>
          <Field label="Date">{({ id }) => <Input id={id} type="date" value={f.sessionDate} onChange={(e) => setF({ ...f, sessionDate: e.target.value })} />}</Field>
          <Field label="Department">{({ id }) => <Select id={id} value={f.targetDepartmentId} onChange={(e) => setF({ ...f, targetDepartmentId: e.target.value })}><option value="">All</option>{org.data?.departments.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</Select>}</Field>
          <Field label="Location">{({ id }) => <Input id={id} value={f.location} onChange={(e) => setF({ ...f, location: e.target.value })} maxLength={200} />}</Field>
          <Field label="Facilitator">{({ id }) => <Input id={id} value={f.facilitator} onChange={(e) => setF({ ...f, facilitator: e.target.value })} maxLength={200} />}</Field>
        </div>
        <Field label="Notes" className="mt-3">{({ id }) => <TextArea id={id} rows={2} value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} maxLength={2000} />}</Field>
      </Modal>
    </Panel>
  );
}

function Content({ factoryId }: { factoryId: string }) {
  const [category, setCategory] = useState("");
  const list = useResource<MedAwarenessContent[]>(medApi.contentPath({ factoryId, category }));
  const [edit, setEdit] = useState<MedAwarenessContent | "new" | null>(null);
  return (
    <Panel flush title="Content" right={<span className="flex gap-2"><FilterSelect label="Topic" value={category} onChange={setCategory}><Options values={AWARENESS_CATEGORIES} empty="All" /></FilterSelect>
      <Button size="sm" variant="primary" iconLeft={<Plus size={13} />} onClick={() => setEdit("new")} data-testid="content-new">New content</Button></span>}>
      <Loaded res={list}>
        {(rows) => rows.length === 0 ? <p className="p-4 text-caption text-fg-tertiary">No content yet.</p> : (
          <ul className="divide-y divide-border-subtle" data-testid="content-list">
            {rows.map((c) => (
              <li key={c.id} className="p-4">
                <div className="flex items-start justify-between gap-3">
                  <div className="min-w-0">
                    <p className="font-semibold" lang="bn">{c.titleBn}</p>
                    {c.titleEn && <p className="text-caption text-fg-tertiary">{c.titleEn}</p>}
                    <p className="mt-1 text-body whitespace-pre-line line-clamp-4" lang="bn">{c.bodyBn}</p>
                    <p className="mt-1 text-caption text-fg-tertiary">{label(c.category)} · updated {fmtTime(c.updatedAt)} · {c.createdByEmail}</p>
                  </div>
                  <span className="flex flex-col items-end gap-2">{c.isPublished ? <Badge tone="success">Published</Badge> : <Badge>Draft</Badge>}<Button size="sm" variant="ghost" onClick={() => setEdit(c)}>Edit</Button></span>
                </div>
              </li>
            ))}
          </ul>
        )}
      </Loaded>
      <ContentDialog value={edit} factoryId={factoryId} onClose={() => setEdit(null)} onDone={() => { setEdit(null); void list.reload(); }} />
    </Panel>
  );
}

function ContentDialog({ value, factoryId, onClose, onDone }: { value: MedAwarenessContent | "new" | null; factoryId: string; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const c = value && value !== "new" ? value : null;
  const init = () => ({ category: c?.category ?? "HYGIENE", titleBn: c?.titleBn ?? "", titleEn: c?.titleEn ?? "", bodyBn: c?.bodyBn ?? "", bodyEn: c?.bodyEn ?? "", isPublished: c?.isPublished ?? false });
  const [f, setF] = useState(init);
  const [key, setKey] = useState<unknown>(null);
  const [topic, setTopic] = useState("");
  const [checks, setChecks] = useState<string[]>([]);
  if (key !== value) { setKey(value); setF(init()); setChecks([]); setTopic(""); }
  return (
    <Modal open={value !== null} onClose={onClose} title={c ? "Edit content" : "New awareness content"} description="Write in Bangla first; English is optional." locked={busy !== null} className="max-w-2xl" testId="content-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !f.titleBn.trim() || !f.bodyBn.trim()} data-testid="content-save"
        onClick={async () => { if (await run("c", () => medApi.saveContent(c?.id ?? null, { factoryId, ...f, titleEn: f.titleEn || null, bodyEn: f.bodyEn || null, expectedVersion: c?.version }), "Content saved")) onDone(); }}>Save</Button></>}>
      <div className="space-y-3">
        <div className="flex items-end gap-2">
          <Field label="Draft with AI: topic" className="flex-1">{({ id }) => <Input id={id} value={topic} onChange={(e) => setTopic(e.target.value)} placeholder="e.g. drinking water in hot weather" maxLength={200} />}</Field>
          <Button iconLeft={<Sparkles size={13} />} disabled={busy !== null || !topic.trim()} onClick={async () => {
            const d = await run("ai", () => medApi.aiAwareness({ topic: topic.trim(), category: f.category, audience: "garment workers" }));
            if (d) { setF({ ...f, titleBn: d.title, bodyBn: d.body }); setChecks(d.checkBeforeUse); }
          }}>Draft</Button>
        </div>
        {checks.length > 0 && <Callout tone="warning" title="AI draft: check before saving"><ul className="list-disc pl-5">{checks.map((x, i) => <li key={i}>{x}</li>)}</ul></Callout>}
        <Field label="Topic">{({ id }) => <Select id={id} value={f.category} onChange={(e) => setF({ ...f, category: e.target.value })}><Options values={AWARENESS_CATEGORIES} /></Select>}</Field>
        <Field label="শিরোনাম (Title, Bangla)">{({ id }) => <Input id={id} lang="bn" value={f.titleBn} onChange={(e) => setF({ ...f, titleBn: e.target.value })} maxLength={200} data-testid="content-title-bn" />}</Field>
        <Field label="বার্তা (Message, Bangla)">{({ id }) => <TextArea id={id} lang="bn" rows={5} value={f.bodyBn} onChange={(e) => setF({ ...f, bodyBn: e.target.value })} maxLength={8000} data-testid="content-body-bn" />}</Field>
        <Field label="Title (English, optional)">{({ id }) => <Input id={id} value={f.titleEn} onChange={(e) => setF({ ...f, titleEn: e.target.value })} maxLength={200} />}</Field>
        <Field label="Message (English, optional)">{({ id }) => <TextArea id={id} rows={3} value={f.bodyEn} onChange={(e) => setF({ ...f, bodyEn: e.target.value })} maxLength={8000} />}</Field>
        <label className="flex items-center gap-2 text-caption"><input type="checkbox" checked={f.isPublished} onChange={(e) => setF({ ...f, isPublished: e.target.checked })} /> Published (shown to workers)</label>
      </div>
    </Modal>
  );
}
