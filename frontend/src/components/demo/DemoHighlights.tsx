"use client";

// The judge demo's shortest way in: one click opens a feature with the role that
// uses it, so nobody has to find the right role and menu first. A feature whose
// role the company doesn't have is left out.

import { Activity, ArrowRight, FileWarning, MessageSquareText, PersonStanding, Shirt, type LucideIcon } from "lucide-react";

export type DemoHighlight = { id: string; roleId: string; path: string; icon: LucideIcon; title: string; note: string };

const QUESTION = "What should I check when a sewing machine vibrates too much?";

/** Each path must be open to its role (see ROLE_MENUS in lib/navigation.ts). */
export const DEMO_HIGHLIGHTS: DemoHighlight[] = [
  { id: "live", roleId: "FactoryManager", path: "/app/fault-to-repair", icon: Activity, title: "Machine fault to repair", note: "A sensor alert starts an AI agent" },
  { id: "video", roleId: "FactoryManager", path: "/app/monitoring/video-test?sample=sewing-operator", icon: PersonStanding, title: "Worker tracking", note: "Run it on a sample floor video" },
  { id: "garment", roleId: "QcOfficer", path: "/app/qc", icon: Shirt, title: "Garment defects", note: "AI checks the photo, a person confirms" },
  { id: "ask", roleId: "FactoryManager", path: `/app/ask?q=${encodeURIComponent(QUESTION)}`, icon: MessageSquareText, title: "Ask the manuals", note: "Answers show their source page" },
  { id: "invoice", roleId: "CommercialOfficer", path: "/app/documents/list?type=commercial.invoice", icon: FileWarning, title: "Invoice against LC", note: "Mismatches found before the bank" }
];

export function DemoHighlights({ roleIds, busy, onOpen }: { roleIds: string[]; busy: string | null; onOpen: (h: DemoHighlight) => void }) {
  const items = DEMO_HIGHLIGHTS.filter((h) => roleIds.includes(h.roleId));
  if (items.length === 0) return null;
  return (
    <section aria-label="Features to see first" data-testid="demo-highlights" className="mt-5">
      <ul className="grid gap-2 sm:grid-cols-2 lg:auto-cols-fr lg:grid-flow-col lg:grid-cols-none">
        {items.map((h, i) => {
          const Icon = h.icon, first = i === 0;
          return (
            <li key={h.id}>
              <button
                type="button"
                disabled={busy !== null}
                onClick={() => onOpen(h)}
                data-testid={`demo-${h.id}-open`}
                className={`group flex h-full w-full items-center gap-3 border p-3 text-left transition-colors focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--accent)] disabled:cursor-wait lg:flex-col lg:items-start lg:gap-2 ${
                  busy !== null && busy !== h.id ? "opacity-60" : ""
                } ${first ? "border-[#CFDC5A] bg-[#CFDC5A] text-[#0c0c0c] enabled:hover:bg-[#dbe676]" : "border-site-fg/15 text-fg-primary enabled:hover:border-[var(--accent)]"}`}
              >
                <Icon size={18} aria-hidden className={`shrink-0 ${first ? "" : "text-accent"}`} />
                <span className="min-w-0 flex-1">
                  <span className="flex items-center gap-1.5 text-[0.98rem] font-medium leading-tight">
                    {busy === h.id ? "Opening…" : h.title}
                    <ArrowRight size={14} aria-hidden className="shrink-0 motion-safe:transition-transform motion-safe:group-hover:translate-x-0.5" />
                  </span>
                  <span className={`mt-1 block text-[0.82rem] leading-snug ${first ? "text-[#0c0c0c]/80" : "text-fg-secondary"}`}>{h.note}</span>
                </span>
              </button>
            </li>
          );
        })}
      </ul>
    </section>
  );
}
