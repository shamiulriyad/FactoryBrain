"use client";

// An assignment history that can be narrowed to a period: whoever was assigned
// on any day of it. Without dates it shows the rows the page already loaded.

import { useState } from "react";
import { HistoryRange, type Range } from "@/components/history/HistoryRange";
import { ErrorState, SkeletonRows } from "@/components/ui/Status";
import { errorMessage } from "@/lib/api";
import { qs } from "@/lib/monitoring";
import { useResource } from "@/lib/useResource";
import type { Assignment } from "@/lib/assignments";
import { AssignmentHistoryTable } from "./shared";

export function AssignmentPeriod({ path, all, showWorker, showWorkstation, testId, rangeId }: {
  /** The history endpoint without dates. */
  path: string;
  all: Assignment[];
  showWorker?: boolean;
  showWorkstation?: boolean;
  testId?: string;
  rangeId: string;
}) {
  const [range, setRange] = useState<Range>({ from: "", to: "" });
  const chosen = Boolean(range.from || range.to);
  const found = useResource<Assignment[]>(chosen ? `${path}${qs({ ...range, limit: 500 })}` : null);
  const rows = chosen ? found.data : all;
  return (
    <>
      <div className="p-3 border-b border-border-subtle"><HistoryRange from={range.from} to={range.to} onChange={setRange} label="Assigned during" testId={rangeId} /></div>
      {rows ? (chosen && rows.length === 0 ? <p className="p-4 text-caption text-fg-tertiary">No assignments in this period.</p>
          : <AssignmentHistoryTable rows={rows} showWorker={showWorker} showWorkstation={showWorkstation} testId={testId} />)
        : found.error ? <ErrorState className="m-4" title="Couldn't load the history" body={errorMessage(found.error)} retryLabel="Try again" onRetry={() => void found.reload()} />
        : <div className="p-4"><SkeletonRows rows={3} rowHeight="h-10" /></div>}
    </>
  );
}
