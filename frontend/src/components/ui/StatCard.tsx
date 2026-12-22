"use client";

import Link from "next/link";
import type { ReactNode } from "react";
import { cn } from "@/lib/cn";
import { Skeleton } from "./Skeleton";

export type StatTone = "neutral" | "good" | "warn" | "bad";

/** Status shows as a small dot by the label (with its name for screen readers); the number itself stays plain. */
const TONE_DOT: Record<StatTone, string | null> = {
  neutral: null,
  good: "bg-[var(--risk-low)]",
  warn: "bg-[var(--risk-medium)]",
  bad: "bg-[var(--risk-high)]"
};
const TONE_NAME: Record<StatTone, string> = { neutral: "", good: "good", warn: "needs attention", bad: "problem" };

type Props = {
  label: ReactNode;
  value: ReactNode;
  /** Small line under the value: unit, comparison, source. */
  hint?: ReactNode;
  tone?: StatTone;
  icon?: ReactNode;
  href?: string;
  loading?: boolean;
  /** Error text replaces the value (never a made-up number). */
  error?: string | null;
  testId?: string;
};

/** KPI tile. Shows a skeleton while loading and the error instead of a number on failure. */
export function StatCard({ label, value, hint, tone = "neutral", icon, href, loading, error, testId }: Props) {
  const dot = TONE_DOT[tone];
  const body = (
    <div className={cn("surface h-full px-5 py-4", href && "card-link")} data-testid={testId} data-tone={tone}>
      <div className="flex items-center justify-between gap-2">
        <p className="flex min-w-0 items-center gap-1.5 text-caption text-fg-secondary">
          {dot && <span className={cn("h-1.5 w-1.5 shrink-0 rounded-full", dot)} aria-hidden />}
          <span className="truncate">{label}</span>
          {dot && <span className="sr-only">({TONE_NAME[tone]})</span>}
        </p>
        {icon && <span className="text-fg-tertiary" aria-hidden>{icon}</span>}
      </div>
      {loading ? (
        <Skeleton className="mt-2 h-8 w-20" />
      ) : error ? (
        <p className="mt-2 text-caption text-[var(--risk-high)]">{error}</p>
      ) : (
        <p className="mt-1.5 text-[28px] leading-[32px] font-light tabular-nums text-fg-primary">{value}</p>
      )}
      {hint && !loading && <p className="mt-1.5 text-caption text-fg-tertiary">{hint}</p>}
    </div>
  );
  return href ? (
    <Link href={href} className="block rounded-[var(--radius-card)]">
      {body}
    </Link>
  ) : (
    body
  );
}
