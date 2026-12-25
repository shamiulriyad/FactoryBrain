"use client";

import { useId, useState } from "react";
import { cn } from "@/lib/cn";
import { Corners } from "./ui";

/** A sample decision as files: what the agent proposed, the evidence and the decision. Sample data. */
const FILES: { name: string; lines: string[] }[] = [
  {
    name: "proposal.json",
    lines: [
      "// proposal · line efficiency agent",
      "{",
      '  "line": "Sewing floor 2 · line 4",',
      '  "signal": "2 hours below plan (92 / 120 pcs)",',
      '  "bottleneck": "collar attach",',
      '  "order_at_risk": "PO-2231 · ex-factory 28 Dec",',
      '  "proposal": "move 1 skilled operator from line 6",',
      '  "risk": "medium",',
      '  "needs": "factory manager approval"',
      "}",
    ],
  },
  {
    name: "evidence.log",
    lines: [
      "// evidence · 5 records",
      "09:00  output    line 4   92 / 120 pcs",
      "10:00  output    line 4   95 / 120 pcs",
      "10:00  analysis  bottleneck = collar attach (time study, 12 Dec)",
      "10:00  plan      line 6   +14 pcs ahead of plan",
      "10:01  alert     → supervisor line 4 · floor in-charge F2",
    ],
  },
  {
    name: "decision.md",
    lines: [
      "# decision",
      "",
      "approved_by: Factory Manager",
      "time: 10:08",
      "reason: line 6 is ahead of plan; operator returns at 14:00",
      "result: line 4 at 118 / 120 pcs by 11:00",
      "",
      "> written to the audit log · cannot be edited",
    ],
  },
];

export function DecisionFile() {
  const [tab, setTab] = useState(0);
  const id = useId();
  return (
    <figure className="relative border border-site-fg/10 bg-site-card p-3 sm:p-4">
      <Corners inset={-4} />
      <div role="tablist" aria-label="Decision files" className="flex items-center gap-1 border-b border-site-fg/10 pb-3">
        {FILES.map((f, i) => (
          <button
            key={f.name}
            type="button"
            role="tab"
            id={`${id}-t${i}`}
            aria-selected={tab === i}
            aria-controls={`${id}-p`}
            tabIndex={tab === i ? 0 : -1}
            onClick={() => setTab(i)}
            onKeyDown={(e) => {
              const step = e.key === "ArrowRight" ? 1 : e.key === "ArrowLeft" ? -1 : 0;
              if (!step) return;
              e.preventDefault();
              const next = (i + step + FILES.length) % FILES.length;
              setTab(next);
              document.getElementById(`${id}-t${next}`)?.focus();
            }}
            className={cn("v2-mono min-h-9 px-2 text-[0.62rem] sm:px-2.5 normal-case tracking-normal", tab === i ? "border border-site-fg/15 bg-site-fg/5 text-site-fg" : "text-site-fg/45 hover:text-site-fg")}
          >
            {f.name}
          </button>
        ))}
        <span className="v2-mono ml-auto hidden border border-site-fg/15 px-2 py-1 text-[0.55rem] text-site-fg/60 sm:inline">• Sample</span>
      </div>
      <pre role="tabpanel" id={`${id}-p`} aria-labelledby={`${id}-t${tab}`} tabIndex={0} className="min-h-[17rem] overflow-x-auto py-4 font-[family-name:var(--font-plex-mono)] text-[0.74rem] leading-[1.75]">
        {FILES[tab].lines.map((l, i) => (
          <span key={i} className="flex">
            <span aria-hidden className="w-8 shrink-0 select-none text-site-fg/20">{String(i + 1).padStart(2, "0")}</span>
            <span className={l.startsWith("//") || l.startsWith(">") ? "text-site-fg/40" : l.startsWith("#") ? "v2-lime" : "text-site-fg/80"}>{l || " "}</span>
          </span>
        ))}
      </pre>
      <figcaption className="v2-mono flex flex-wrap justify-between gap-2 border-t border-site-fg/10 pt-3 text-[0.55rem]">
        <span className="text-site-fg/45">Read-only · 3 files · sample data</span>
        <span className="v2-lime">Signal · evidence · proposal · decision</span>
      </figcaption>
    </figure>
  );
}
