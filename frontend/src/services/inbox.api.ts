// Factory email inbox (/api/inbox/**). Mailboxes are read over IMAP by the
// server (read-only: nothing is ever sent). The server decides every
// permission and keeps every factory's mail apart.

import { apiJson } from "@/lib/api";

const BASE = "/api/inbox";

export type InboxStatus = "NEW" | "DOCUMENT_CREATED" | "DISMISSED";

export type Mailbox = {
  id: string; factoryId: string; name: string; host: string; port: number; useSsl: boolean; username: string; folder: string; isActive: boolean;
  lastPolledAt?: string | null; lastError?: string | null; lastUid?: number | null; messages: number; newMessages: number; version: number;
};

export type MailboxWrite = {
  factoryId?: string; name?: string; host?: string; port?: number; useSsl?: boolean; username?: string; password?: string; folder?: string;
  isActive?: boolean; expectedVersion?: number;
};

export type InboxMessageItem = {
  id: string; factoryId: string; mailboxId: string; mailboxName: string; fromAddress?: string | null; fromName?: string | null; subject: string;
  receivedAt: string; suggestedTypeCode?: string | null; suggestedTypeName?: string | null; suggestedCategory?: string | null; status: InboxStatus; attachments: number;
};

export type InboxAttachment = {
  id: string; fileName: string; contentType: string; sizeBytes: number; suggestedTypeCode?: string | null; suggestedTypeName?: string | null;
  documentId?: string | null; documentReference?: string | null;
};

export type InboxMessageDetail = {
  message: InboxMessageItem; toAddresses?: string | null; bodyText?: string | null; attachments: InboxAttachment[];
  handledByEmail?: string | null; handledAt?: string | null;
};

export type InboxPage = { items: InboxMessageItem[]; page: number; pageSize: number; total: number };

export type SyncResult = { mailboxId: string; read: number; stored: number; duplicates: number; error?: string | null };

const q = (p: Record<string, string | number | undefined>) => {
  const s = Object.entries(p).filter(([, v]) => v !== undefined && v !== "").map(([k, v]) => `${k}=${encodeURIComponent(String(v))}`).join("&");
  return s ? `?${s}` : "";
};

export const inboxPaths = {
  mailboxes: (factoryId?: string) => `${BASE}/mailboxes${q({ factoryId })}`,
  messages: (p: { factoryId?: string; status?: string; category?: string; q?: string; from?: string; to?: string; page?: number; pageSize?: number }) => `${BASE}/messages${q(p)}`,
  message: (id: string) => `${BASE}/messages/${encodeURIComponent(id)}`,
  attachment: (id: string) => `${BASE}/attachments/${encodeURIComponent(id)}`
};

export const createMailbox = (body: MailboxWrite) => apiJson<Mailbox>(`${BASE}/mailboxes`, { method: "POST", body });
export const updateMailbox = (id: string, body: MailboxWrite) => apiJson<Mailbox>(`${BASE}/mailboxes/${encodeURIComponent(id)}`, { method: "PUT", body });
export const testMailbox = (id: string) => apiJson<{ ok: boolean; error?: string | null }>(`${BASE}/mailboxes/${encodeURIComponent(id)}/test`, { method: "POST", timeoutMs: 60_000 });
export const syncMailbox = (id: string) => apiJson<SyncResult>(`${BASE}/mailboxes/${encodeURIComponent(id)}/sync`, { method: "POST", timeoutMs: 120_000 });

export const createDocumentFromMail = (messageId: string, body: { attachmentId?: string; typeCode?: string; allowAi?: boolean }) =>
  apiJson<InboxMessageDetail>(`${BASE}/messages/${encodeURIComponent(messageId)}/documents`, { method: "POST", body, timeoutMs: 120_000 });
export const dismissMessage = (id: string) => apiJson<InboxMessageDetail>(`${BASE}/messages/${encodeURIComponent(id)}/dismiss`, { method: "POST" });
export type ReplyDraft = { to?: string | null; subject: string; body: string; checkBeforeSending: string[]; provider: string; model: string; aiGenerated: boolean };
export const draftReply = (id: string, body: { language?: "SAME" | "ENGLISH" | "BANGLA"; instructions?: string }) =>
  apiJson<ReplyDraft>(`${BASE}/messages/${encodeURIComponent(id)}/reply-draft`, { method: "POST", body, timeoutMs: 120_000 });
export const reopenMessage = (id: string) => apiJson<InboxMessageDetail>(`${BASE}/messages/${encodeURIComponent(id)}/reopen`, { method: "POST" });
