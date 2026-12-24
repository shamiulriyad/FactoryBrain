"use client";

// /app/inbox — mail read from the factory mailboxes (IMAP, read-only: nothing
// is ever sent). Each message shows the document type its words point to; an
// attachment becomes a draft document through the document engine with your
// own document rights, or the message is dismissed. Administrators connect
// the mailboxes here. Everything comes from /api/inbox/**.

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";
import { Copy, Download, ExternalLink, FilePlus2, Mail, MailX, PlugZap, RefreshCw, RotateCcw, Settings2, Sparkles } from "lucide-react";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Badge, type BadgeTone } from "@/components/ui/Badge";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field, FilterSelect, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { useToast } from "@/components/ui/Toast";
import { useMyFactories } from "@/components/workers/shared";
import { useResource } from "@/lib/useResource";
import { errorMessage } from "@/lib/api";
import { can, useAuthStore } from "@/lib/auth";
import { P } from "@/lib/access";
import { formatDateTime } from "@/lib/format";
import { docsApi, type DocCatalog } from "@/lib/documents";
import { downloadOriginal } from "@/services/merchandising.api";
import {
  createDocumentFromMail, createMailbox, dismissMessage, draftReply, inboxPaths, reopenMessage, syncMailbox, testMailbox, updateMailbox,
  type InboxMessageDetail, type InboxPage, type InboxStatus, type Mailbox, type ReplyDraft
} from "@/services/inbox.api";
import { HistoryRange } from "@/components/history/HistoryRange";
import { Pagination } from "@/components/access/shared";

const STATUS_LABEL: Record<InboxStatus, string> = { NEW: "New", DOCUMENT_CREATED: "Document made", DISMISSED: "Dismissed" };
const STATUS_TONE: Record<InboxStatus, BadgeTone> = { NEW: "info", DOCUMENT_CREATED: "success", DISMISSED: "neutral" };

function size(n: number) {
  return n < 1024 ? `${n} B` : n < 1024 * 1024 ? `${(n / 1024).toFixed(0)} KB` : `${(n / 1024 / 1024).toFixed(1)} MB`;
}

export default function InboxPage() {
  const user = useAuthStore((s) => s.user);
  const reader = can(user, P.InboxView);
  const manager = can(user, P.InboxManage);
  const { factories } = useMyFactories();
  const [factoryId, setFactoryId] = useState("");
  useEffect(() => { if (!factoryId && factories?.length) setFactoryId(factories[0].id); }, [factories, factoryId]);
  const [status, setStatus] = useState<string>("NEW");
  const [search, setSearch] = useState("");
  const [term, setTerm] = useState("");
  const [range, setRange] = useState({ from: "", to: "" });
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [factoryId, status, term, range]);
  useEffect(() => { const t = setTimeout(() => setTerm(search.trim()), 300); return () => clearTimeout(t); }, [search]);
  const [selected, setSelected] = useState<string | null>(null);
  const [showBoxes, setShowBoxes] = useState(false);

  const list = useResource<InboxPage>(reader && factoryId ? inboxPaths.messages({ factoryId, status: status || undefined, q: term || undefined, from: range.from || undefined, to: range.to || undefined, page, pageSize: 50 }) : null, { pollMs: 60_000 });
  const items = useMemo(() => list.data?.items ?? [], [list.data]);
  useEffect(() => { if (selected && list.data && !items.some((m) => m.id === selected)) setSelected(null); }, [items, list.data, selected]);

  return (
    <div className="page" data-testid="inbox-page">
      <PageHeader
        eyebrow="Operations"
        title="Inbox"
        description="Mail from buyers, suppliers and banks, read from the factory mailboxes. Turn an attachment into a draft document, or dismiss the message. Nothing is ever sent from here."
        actions={<>
          {(factories?.length ?? 0) > 1 && (
            <FilterSelect label="Factory" value={factoryId} onChange={(v) => { setFactoryId(v); setSelected(null); }} testId="inbox-factory">
              {factories!.map((f) => <option key={f.id} value={f.id}>{f.code} · {f.name}</option>)}
            </FilterSelect>
          )}
          {manager && <Button variant="secondary" iconLeft={<Settings2 size={14} />} onClick={() => setShowBoxes((x) => !x)} data-testid="inbox-mailboxes-toggle">Mailboxes</Button>}
        </>}
      />

      {manager && showBoxes && factoryId && <Mailboxes factoryId={factoryId} onRead={() => void list.reload()} />}

      {!reader ? (
        <Callout tone="info" className="mt-4" title="Mailbox administration only">Your role connects the factory mailboxes; reading the mail is for the desks that receive it.</Callout>
      ) : (
        <div className="mt-4 grid gap-4 lg:grid-cols-[minmax(0,2fr)_minmax(0,3fr)]">
          <Panel title="Messages" subtitle={list.data ? `${list.data.total} message(s)` : undefined} flush
            right={<Button size="sm" variant="ghost" iconLeft={<RefreshCw size={13} />} onClick={() => void list.reload()}>Refresh</Button>}>
            <div className="flex flex-wrap items-end gap-2 p-3 border-b border-border-subtle">
              <FilterSelect label="Status" value={status} onChange={setStatus} testId="inbox-status">
                <option value="NEW">New</option>
                <option value="DOCUMENT_CREATED">Document made</option>
                <option value="DISMISSED">Dismissed</option>
                <option value="">All</option>
              </FilterSelect>
              <Field label="Search">{(a) => <Input id={a.id} value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Subject or sender" data-testid="inbox-search" />}</Field>
              <HistoryRange from={range.from} to={range.to} onChange={setRange} label="Received" testId="inbox-range" />
            </div>
            {list.error && !list.data ? (
              <Callout tone="danger" className="m-3" title="Could not load the inbox">{errorMessage(list.error)}</Callout>
            ) : items.length === 0 ? (
              <p className="p-6 text-center text-caption text-fg-tertiary">{list.data ? "No messages here." : "Loading…"}</p>
            ) : (
              <ul className="divide-y divide-border-subtle" data-testid="inbox-list">
                {items.map((m) => (
                  <li key={m.id}>
                    <button type="button" onClick={() => setSelected(m.id)}
                      className={`w-full text-left px-4 py-3 hover:bg-surface-2 ${selected === m.id ? "bg-surface-2" : ""}`} data-testid="inbox-item">
                      <div className="flex items-center justify-between gap-2">
                        <span className="truncate font-medium text-fg-primary">{m.subject}</span>
                        <span className="shrink-0 text-caption text-fg-tertiary">{formatDateTime(m.receivedAt)}</span>
                      </div>
                      <div className="mt-0.5 flex flex-wrap items-center gap-2 text-caption text-fg-tertiary">
                        <span className="truncate">{m.fromName || m.fromAddress || "Unknown sender"}</span>
                        {m.suggestedTypeName && <Badge tone="accent">{m.suggestedTypeName}</Badge>}
                        {m.attachments > 0 && <span>{m.attachments} attachment(s)</span>}
                        {status === "" && <Badge tone={STATUS_TONE[m.status]}>{STATUS_LABEL[m.status]}</Badge>}
                      </div>
                    </button>
                  </li>
                ))}
              </ul>
            )}
            {list.data && list.data.total > list.data.pageSize && <Pagination page={list.data.page} pageSize={list.data.pageSize} total={list.data.total} onPage={setPage} />}
          </Panel>
          {selected ? <MessageView id={selected} factoryId={factoryId} onChanged={() => void list.reload()} />
            : <Panel><p className="p-6 text-center text-caption text-fg-tertiary"><Mail className="mx-auto mb-2" size={20} aria-hidden />Choose a message to read it.</p></Panel>}
        </div>
      )}
    </div>
  );
}

function MessageView({ id, factoryId, onChanged }: { id: string; factoryId: string; onChanged: () => void }) {
  const toast = useToast();
  const res = useResource<InboxMessageDetail>(`${inboxPaths.message(id)}`);
  const catalog = useResource<DocCatalog>(factoryId ? docsApi.catalog(factoryId) : null);
  const types = useMemo(() => (catalog.data?.types ?? []).filter((t) => t.canCreate && !t.generated), [catalog.data]);
  const [typeFor, setTypeFor] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState<string | null>(null);
  const d = res.data;
  if (res.error && !d) return <Callout tone="danger" title="Could not load the message">{errorMessage(res.error)}</Callout>;
  if (!d) return <Panel><p className="p-6 text-caption text-fg-tertiary">Loading…</p></Panel>;
  const m = d.message;

  async function run(key: string, work: () => Promise<InboxMessageDetail>, done: string) {
    setBusy(key);
    try {
      const next = await work();
      res.setData?.(next);
      toast.push({ title: done, tone: "success" });
      onChanged();
    } catch (e) {
      toast.push({ title: "Not done", description: errorMessage(e), tone: "error" });
    } finally {
      setBusy(null);
    }
  }

  const pick = (key: string, suggested?: string | null) => typeFor[key] ?? (suggested && types.some((t) => t.code === suggested) ? suggested : "");

  return (
    <Panel title={m.subject} subtitle={`${m.fromName ? `${m.fromName} · ` : ""}${m.fromAddress ?? ""} · ${formatDateTime(m.receivedAt)} · ${m.mailboxName}`}
      right={<Badge tone={STATUS_TONE[m.status]}>{STATUS_LABEL[m.status]}</Badge>} testId="inbox-message">
      <div className="space-y-4">
        {m.suggestedTypeName && <p className="text-caption text-fg-secondary">Looks like: <strong>{m.suggestedTypeName}</strong> (from the subject, file names and text; check before you create).</p>}
        {d.handledByEmail && <p className="text-caption text-fg-tertiary">Handled by {d.handledByEmail}{d.handledAt ? ` on ${formatDateTime(d.handledAt)}` : ""}.</p>}

        <div>
          <p className="text-caption font-semibold mb-2">Attachments</p>
          {d.attachments.length === 0 ? <p className="text-caption text-fg-tertiary">No document attachments (other file types are not kept).</p> : (
            <ul className="space-y-2" data-testid="inbox-attachments">
              {d.attachments.map((a) => (
                <li key={a.id} className="rounded-lg border border-border-subtle p-3">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <span className="font-medium">{a.fileName} <span className="text-caption text-fg-tertiary">· {size(a.sizeBytes)}</span></span>
                    <Button size="sm" variant="ghost" iconLeft={<Download size={13} />}
                      onClick={() => void downloadOriginal(inboxPaths.attachment(a.id), a.fileName).catch((e) => toast.push({ title: "Download failed", description: errorMessage(e), tone: "error" }))}>
                      Download
                    </Button>
                  </div>
                  {a.documentId ? (
                    <p className="mt-2 text-caption">Draft document <Link className="text-accent underline" href={`/app/documents/${a.documentId}`}>{a.documentReference ?? "open"}</Link> was made from it.</p>
                  ) : types.length > 0 ? (
                    <div className="mt-2 flex flex-wrap items-end gap-2">
                      <Field label="Document type">
                        {(f) => (
                          <Select id={f.id} value={pick(a.id, a.suggestedTypeCode ?? m.suggestedTypeCode)} onChange={(e) => setTypeFor((x) => ({ ...x, [a.id]: e.target.value }))} data-testid="inbox-doc-type">
                            <option value="">Detect from the file…</option>
                            {types.map((t) => <option key={t.code} value={t.code}>{t.categoryName} · {t.name}</option>)}
                          </Select>
                        )}
                      </Field>
                      <Button size="sm" variant="primary" iconLeft={<FilePlus2 size={13} />} disabled={busy !== null}
                        onClick={() => void run(a.id, () => createDocumentFromMail(m.id, { attachmentId: a.id, typeCode: pick(a.id, a.suggestedTypeCode ?? m.suggestedTypeCode) || undefined }), "Draft document created")}
                        data-testid="inbox-make-document">
                        {busy === a.id ? "Creating…" : "Make draft document"}
                      </Button>
                    </div>
                  ) : <p className="mt-2 text-caption text-fg-tertiary">Your role prepares no document types in this factory.</p>}
                </li>
              ))}
            </ul>
          )}
        </div>

        <div>
          <p className="text-caption font-semibold mb-1">Message</p>
          {d.toAddresses && <p className="text-caption text-fg-tertiary mb-1">To: {d.toAddresses}</p>}
          <pre className="max-h-96 overflow-auto whitespace-pre-wrap rounded-lg bg-surface-2 p-3 text-caption font-sans">{d.bodyText || "(no text)"}</pre>
        </div>

        <ReplyDraftPanel key={m.id} messageId={m.id} fromAddress={m.fromAddress} />

        <div className="flex flex-wrap gap-2">
          {m.status === "DISMISSED" ? (
            <Button size="sm" variant="secondary" iconLeft={<RotateCcw size={13} />} disabled={busy !== null}
              onClick={() => void run("reopen", () => reopenMessage(m.id), "Message reopened")}>Reopen</Button>
          ) : (
            <Button size="sm" variant="secondary" iconLeft={<MailX size={13} />} disabled={busy !== null}
              onClick={() => void run("dismiss", () => dismissMessage(m.id), "Message dismissed")} data-testid="inbox-dismiss">Dismiss</Button>
          )}
        </div>
      </div>
    </Panel>
  );
}

/** An AI draft of a reply: the person edits it and sends it from their own mail. BunonBrain never sends mail. */
function ReplyDraftPanel({ messageId, fromAddress }: { messageId: string; fromAddress?: string | null }) {
  const toast = useToast();
  const [open, setOpen] = useState(false);
  const [language, setLanguage] = useState<"SAME" | "ENGLISH" | "BANGLA">("SAME");
  const [instructions, setInstructions] = useState("");
  const [busy, setBusy] = useState(false);
  const [draft, setDraft] = useState<ReplyDraft | null>(null);
  const [subject, setSubject] = useState("");
  const [text, setText] = useState("");

  async function make() {
    setBusy(true);
    try {
      const d = await draftReply(messageId, { language, instructions: instructions.trim() || undefined });
      setDraft(d); setSubject(d.subject); setText(d.body);
    } catch (e) {
      toast.push({ title: "No draft", description: errorMessage(e), tone: "error" });
    } finally {
      setBusy(false);
    }
  }
  async function copy() {
    try { await navigator.clipboard.writeText(`Subject: ${subject}\n\n${text}`); toast.push({ title: "Copied", tone: "success" }); }
    catch { toast.push({ title: "Copy failed", description: "Select the text and copy it by hand.", tone: "error" }); }
  }
  const mailto = `mailto:${encodeURIComponent(draft?.to ?? fromAddress ?? "")}?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(text)}`;

  if (!open) return <Button size="sm" variant="secondary" iconLeft={<Sparkles size={13} />} onClick={() => setOpen(true)} data-testid="inbox-reply-open">Draft reply (AI)</Button>;
  return (
    <div className="rounded-lg border border-border-subtle p-3 space-y-3" data-testid="inbox-reply">
      <p className="text-caption text-fg-secondary">AI drafts a reply from this email only. It never sends anything: check and edit the draft, then send it from your own mail.</p>
      <div className="flex flex-wrap items-end gap-2">
        <Field label="Write in">
          {(f) => (
            <Select id={f.id} value={language} onChange={(e) => setLanguage(e.target.value as "SAME" | "ENGLISH" | "BANGLA")} data-testid="inbox-reply-language">
              <option value="SAME">Same as the email</option>
              <option value="ENGLISH">English</option>
              <option value="BANGLA">Bangla</option>
            </Select>
          )}
        </Field>
        <Field label="Instructions (optional)" className="min-w-[260px] flex-1">
          {(f) => <Input id={f.id} value={instructions} maxLength={1000} onChange={(e) => setInstructions(e.target.value)} placeholder="e.g. say the samples go out on Monday" data-testid="inbox-reply-instructions" />}
        </Field>
        <Button size="sm" variant="primary" iconLeft={<Sparkles size={13} />} disabled={busy} onClick={() => void make()} data-testid="inbox-reply-make">
          {busy ? "Drafting…" : draft ? "Draft again" : "Draft"}
        </Button>
      </div>
      {draft && (
        <>
          {draft.checkBeforeSending.length > 0 && (
            <Callout tone="warning" title="Check before sending">
              <ul className="list-disc pl-4">{draft.checkBeforeSending.map((c, i) => <li key={i}>{c}</li>)}</ul>
            </Callout>
          )}
          <Field label="Subject">{(f) => <Input id={f.id} value={subject} onChange={(e) => setSubject(e.target.value)} data-testid="inbox-reply-subject" />}</Field>
          <Field label="Reply">{(f) => <TextArea id={f.id} rows={10} value={text} onChange={(e) => setText(e.target.value)} data-testid="inbox-reply-body" />}</Field>
          <div className="flex flex-wrap items-center gap-2">
            <Button size="sm" variant="secondary" iconLeft={<Copy size={13} />} onClick={() => void copy()}>Copy</Button>
            <a className="inline-flex items-center gap-1 text-caption text-accent underline" href={mailto} data-testid="inbox-reply-mailto"><ExternalLink size={13} /> Open in my email app</a>
            <span className="text-caption text-fg-tertiary">Drafted by {draft.provider} · {draft.model}</span>
          </div>
        </>
      )}
    </div>
  );
}

function Mailboxes({ factoryId, onRead }: { factoryId: string; onRead: () => void }) {
  const toast = useToast();
  const res = useResource<Mailbox[]>(inboxPaths.mailboxes(factoryId));
  const [editing, setEditing] = useState<Mailbox | "new" | null>(null);
  const [busy, setBusy] = useState<string | null>(null);

  async function act(key: string, work: () => Promise<string>) {
    setBusy(key);
    try { toast.push({ title: await work(), tone: "success" }); }
    catch (e) { toast.push({ title: "Not done", description: errorMessage(e), tone: "error" }); }
    finally { setBusy(null); void res.reload(); }
  }

  return (
    <Panel className="mt-4" title="Mailboxes" subtitle="Read over IMAP, read-only. Gmail and Outlook need an app password (with two-step sign-in turned on)." flush testId="inbox-mailboxes"
      right={<Button size="sm" variant="primary" iconLeft={<PlugZap size={13} />} onClick={() => setEditing("new")} data-testid="mailbox-new">Connect mailbox</Button>}>
      {res.error && !res.data ? <Callout tone="danger" className="m-3" title="Could not load the mailboxes">{errorMessage(res.error)}</Callout>
        : (res.data ?? []).length === 0 ? <p className="p-4 text-caption text-fg-tertiary">No mailbox is connected yet.</p> : (
          <table className="data-table">
            <thead><tr><th>Mailbox</th><th>Account</th><th>Last read</th><th className="text-right">New / all</th><th><span className="sr-only">Actions</span></th></tr></thead>
            <tbody>
              {res.data!.map((b) => (
                <tr key={b.id}>
                  <td><span className="font-medium">{b.name}</span>{!b.isActive && <Badge className="ml-2">Paused</Badge>}</td>
                  <td className="text-caption">{b.username}<br /><span className="text-fg-tertiary">{b.host}:{b.port} · {b.folder}</span></td>
                  <td className="text-caption">{b.lastPolledAt ? formatDateTime(b.lastPolledAt) : "Never"}{b.lastError && <span className="block text-[var(--danger)]">{b.lastError}</span>}</td>
                  <td className="text-right tabular-nums">{b.newMessages} / {b.messages}</td>
                  <td className="whitespace-nowrap text-right">
                    <Button size="sm" variant="ghost" disabled={busy !== null}
                      onClick={() => void act(`t${b.id}`, async () => { const r = await testMailbox(b.id); if (!r.ok) throw new Error(r.error ?? "The connection failed."); return "Connected"; })}>Test</Button>
                    <Button size="sm" variant="ghost" disabled={busy !== null}
                      onClick={() => void act(`s${b.id}`, async () => { const r = await syncMailbox(b.id); onRead(); if (r.error) throw new Error(r.error); return `${r.stored} new message(s)`; })}>
                      {busy === `s${b.id}` ? "Reading…" : "Read now"}
                    </Button>
                    <Button size="sm" variant="ghost" onClick={() => setEditing(b)}>Edit</Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      <MailboxModal value={editing} factoryId={factoryId} onClose={() => setEditing(null)} onSaved={() => void res.reload()} />
    </Panel>
  );
}

function MailboxModal({ value, factoryId, onClose, onSaved }: { value: Mailbox | "new" | null; factoryId: string; onClose: () => void; onSaved: () => void }) {
  const toast = useToast();
  const editing = value && value !== "new" ? value : null;
  const blank = { name: "", host: "imap.gmail.com", port: "993", useSsl: true, username: "", password: "", folder: "INBOX", isActive: true };
  const [f, setF] = useState(blank);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (!value) return;
    setError(null);
    setF(editing ? { name: editing.name, host: editing.host, port: String(editing.port), useSsl: editing.useSsl, username: editing.username, password: "", folder: editing.folder, isActive: editing.isActive } : blank);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [value]);

  async function save(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const body = { name: f.name.trim(), host: f.host.trim(), port: Number(f.port), useSsl: f.useSsl, username: f.username.trim(), folder: f.folder.trim() || "INBOX", isActive: f.isActive, password: f.password || undefined };
      if (editing) await updateMailbox(editing.id, { ...body, expectedVersion: editing.version });
      else await createMailbox({ ...body, factoryId });
      toast.push({ title: editing ? "Mailbox saved" : "Mailbox connected", tone: "success" });
      onSaved();
      onClose();
    } catch (err) {
      setError(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }

  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF((x) => ({ ...x, [k]: e.target.value }));
  return (
    <Modal open={!!value} onClose={onClose} locked={busy} title={editing ? `Edit ${editing.name}` : "Connect a mailbox"} testId="mailbox-form"
      description="BunonBrain only reads this folder; it never sends, moves or deletes mail. The password is stored encrypted on the server and never shown again."
      footer={<><Button variant="ghost" onClick={onClose} disabled={busy}>Cancel</Button><Button variant="primary" type="submit" form="mailbox-form-el" disabled={busy} data-testid="mailbox-save">{busy ? "Saving…" : "Save"}</Button></>}>
      <form id="mailbox-form-el" className="space-y-3" onSubmit={save}>
        {error && <Callout tone="danger" title="Not saved">{error}</Callout>}
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Field label="Name">{(a) => <Input id={a.id} value={f.name} onChange={set("name")} required maxLength={80} placeholder="Merchandising" data-testid="mailbox-name" />}</Field>
          <Field label="Email / username">{(a) => <Input id={a.id} value={f.username} onChange={set("username")} required maxLength={200} data-testid="mailbox-username" />}</Field>
          <Field label="IMAP host" hint="Gmail: imap.gmail.com · Outlook: outlook.office365.com">{(a) => <Input id={a.id} value={f.host} onChange={set("host")} required maxLength={200} />}</Field>
          <Field label="Port">{(a) => <Input id={a.id} type="number" min={1} max={65535} value={f.port} onChange={set("port")} required />}</Field>
          <Field label={editing ? "New password (leave empty to keep)" : "App password"}>{(a) => <Input id={a.id} type="password" autoComplete="new-password" value={f.password} onChange={set("password")} required={!editing} maxLength={500} data-testid="mailbox-password" />}</Field>
          <Field label="Folder">{(a) => <Input id={a.id} value={f.folder} onChange={set("folder")} maxLength={120} />}</Field>
        </div>
        <label className="flex items-center gap-2 text-body"><input type="checkbox" checked={f.useSsl} onChange={(e) => setF({ ...f, useSsl: e.target.checked })} /> SSL (recommended)</label>
        {editing && <label className="flex items-center gap-2 text-body"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} /> Read this mailbox</label>}
      </form>
    </Modal>
  );
}
