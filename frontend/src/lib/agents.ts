// Small helpers for the per-company agent pages.

import type { AgentDefinition } from "@/services/contracts";

/** "5 min ago" style label for an agent's last run. */
export function ago(iso?: string | null): string {
  if (!iso) return "never";
  const mins = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 60_000));
  if (mins < 1) return "just now";
  if (mins < 60) return `${mins} min ago`;
  const hours = Math.round(mins / 60);
  if (hours < 24) return `${hours} h ago`;
  return new Date(iso).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });
}

/** The agent's "How it works" page for its company. */
export function agentHref(a: Pick<AgentDefinition, "id" | "factoryId">): string {
  const q = a.factoryId ? `?factoryId=${encodeURIComponent(a.factoryId)}` : "";
  return `/app/agents/${encodeURIComponent(a.id)}${q}`;
}
