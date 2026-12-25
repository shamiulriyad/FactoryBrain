"use client";

import { cn } from "@/lib/cn";
import { markColor } from "@/lib/markColor";

export type AgentGlyph =
  | "line-throughput"
  | "maintenance"
  | "orchestrator"
  | "qc"
  | "merch"
  | "planning"
  | "store"
  | "quality"
  | "workforce";

export const AGENT_PALETTE: Record<AgentGlyph, { strong: string; soft: string; ring: string; label: string }> = {
  "line-throughput": {
    strong: "#7CD3F0",
    soft: "rgba(124, 211, 240, 0.18)",
    ring: "rgba(124, 211, 240, 0.4)",
    label: "Line Throughput"
  },
  maintenance: {
    strong: "#F0B97C",
    soft: "rgba(240, 185, 124, 0.18)",
    ring: "rgba(240, 185, 124, 0.4)",
    label: "Maintenance"
  },
  orchestrator: {
    strong: "#7CE0B8",
    soft: "rgba(124, 224, 184, 0.18)",
    ring: "rgba(124, 224, 184, 0.4)",
    label: "Orchestrator"
  },
  qc: {
    strong: "#C59CF2",
    soft: "rgba(197, 156, 242, 0.18)",
    ring: "rgba(197, 156, 242, 0.4)",
    label: "QC Defect"
  },
  merch: {
    strong: "#F28CB1",
    soft: "rgba(242, 140, 177, 0.18)",
    ring: "rgba(242, 140, 177, 0.4)",
    label: "Merchandising"
  },
  planning: {
    strong: "#8FA8F5",
    soft: "rgba(143, 168, 245, 0.18)",
    ring: "rgba(143, 168, 245, 0.4)",
    label: "Planning"
  },
  store: {
    strong: "#E8D36B",
    soft: "rgba(232, 211, 107, 0.18)",
    ring: "rgba(232, 211, 107, 0.4)",
    label: "Store"
  },
  quality: {
    strong: "#9BE07C",
    soft: "rgba(155, 224, 124, 0.18)",
    ring: "rgba(155, 224, 124, 0.4)",
    label: "Quality"
  },
  workforce: {
    strong: "#F09A7C",
    soft: "rgba(240, 154, 124, 0.18)",
    ring: "rgba(240, 154, 124, 0.4)",
    label: "Workforce"
  }
};

/** Map agent id → glyph. */
export const AGENT_GLYPH: Record<string, AgentGlyph> = {
  "line-throughput-agent": "line-throughput",
  "maintenance-agent": "maintenance",
  "manager-agent": "orchestrator",
  "qc-defect-agent": "qc",
  "merchandising-agent": "merch",
  "planning-agent": "planning",
  "store-agent": "store",
  "quality-agent": "quality",
  "workforce-agent": "workforce"
};

type Props = {
  agentId: string;
  size?: number;
  className?: string;
  framed?: boolean;
  /** Active highlight ring (used when the agent is selected from Ask). */
  active?: boolean;
};

export function AgentAvatar({ agentId, size = 22, className, framed = true, active = false }: Props) {
  const glyph = AGENT_GLYPH[agentId] ?? "orchestrator";
  const palette = AGENT_PALETTE[glyph];
  return (
    <span
      className={cn(
        "inline-flex items-center justify-center rounded-md",
        framed && "border",
        active && "ring-2 ring-offset-1 ring-offset-canvas",
        className
      )}
      style={{
        width: size + (framed ? 12 : 0),
        height: size + (framed ? 12 : 0),
        background: framed ? palette.soft : "transparent",
        borderColor: framed ? palette.ring : "transparent",
        // @ts-expect-error — CSS variable for active ring
        "--tw-ring-color": markColor(palette.strong)
      }}
      aria-hidden
    >
      <GlyphSvg kind={glyph} size={size} color={markColor(palette.strong)} />
    </span>
  );
}

function GlyphSvg({ kind, size, color }: { kind: AgentGlyph; size: number; color: string }) {
  const props = { width: size, height: size, viewBox: "0 0 24 24", "aria-hidden": true } as const;
  switch (kind) {
    case "line-throughput":
      // Gauge dial + arrow — line efficiency at a glance
      return (
        <svg {...props}>
          <path
            d="M4 16 a8 8 0 0 1 16 0"
            stroke={color}
            strokeWidth="1.6"
            strokeLinecap="round"
            fill="none"
            opacity="0.7"
          />
          <path d="M4 16 H7 M17 16 H20" stroke={color} strokeWidth="1.4" strokeLinecap="round" opacity="0.6" />
          <line x1="12" y1="16" x2="16" y2="9" stroke={color} strokeWidth="1.8" strokeLinecap="round" />
          <circle cx="12" cy="16" r="1.6" fill={color} />
        </svg>
      );
    case "maintenance":
      // Spanner + bearing ring
      return (
        <svg {...props}>
          <path
            d="M14.5 3 a5 5 0 0 1 5 5 a5 5 0 0 1-1 3 L21 14 l-3 3 -3-3 a5 5 0 0 1-5-5 a5 5 0 0 1 1-3 L9 3.5 L11 1.5 L13.5 4 Z"
            fill={color}
            opacity="0.92"
          />
          <circle cx="14.5" cy="8" r="1.8" fill="#04231C" opacity="0.7" />
          <path d="M4 18 L9 13 M4 21 L7 18" stroke={color} strokeWidth="1.5" strokeLinecap="round" />
        </svg>
      );
    case "orchestrator":
      // Three nodes + links — orchestrator fan-out
      return (
        <svg {...props}>
          <line x1="12" y1="5" x2="6" y2="17" stroke={color} strokeWidth="1.4" opacity="0.5" />
          <line x1="12" y1="5" x2="18" y2="17" stroke={color} strokeWidth="1.4" opacity="0.5" />
          <line x1="12" y1="5" x2="12" y2="14" stroke={color} strokeWidth="1.4" opacity="0.5" />
          <circle cx="12" cy="4" r="2.6" fill={color} />
          <circle cx="5" cy="18" r="2.2" fill={color} opacity="0.85" />
          <circle cx="12" cy="20" r="2.2" fill={color} opacity="0.85" />
          <circle cx="19" cy="18" r="2.2" fill={color} opacity="0.85" />
        </svg>
      );
    case "qc":
      // A shirt under a magnifier — garment inspection
      return (
        <svg {...props}>
          <path d="M7 3 L3.5 5.5 L5 9 L6.5 8.2 V19 H15" stroke={color} strokeWidth="1.5" strokeLinejoin="round" fill="none" opacity="0.7" />
          <path d="M7 3 Q9.5 5 12 3 L15.5 5.5 L14.6 7.6" stroke={color} strokeWidth="1.5" strokeLinejoin="round" fill="none" opacity="0.7" />
          <circle cx="15.5" cy="13.5" r="3.6" stroke={color} strokeWidth="1.8" fill="none" />
          <line x1="18.2" y1="16.2" x2="21" y2="19" stroke={color} strokeWidth="2" strokeLinecap="round" />
        </svg>
      );
    case "merch":
      // A buyer's order tag on a hanger
      return (
        <svg {...props}>
          <path d="M12 3.5 a1.8 1.8 0 1 1 1.8 1.8 L12 7 M12 7 L3.5 13 H20.5 Z" stroke={color} strokeWidth="1.5" strokeLinejoin="round" strokeLinecap="round" fill="none" opacity="0.75" />
          <rect x="8" y="15" width="8" height="6" rx="1.2" fill={color} opacity="0.9" />
          <circle cx="10" cy="18" r="0.9" fill="#04231C" opacity="0.7" />
        </svg>
      );
    case "planning":
      // Calendar with plan bars
      return (
        <svg {...props}>
          <rect x="3.5" y="5" width="17" height="15" rx="2" stroke={color} strokeWidth="1.5" fill="none" opacity="0.7" />
          <path d="M8 3 V7 M16 3 V7" stroke={color} strokeWidth="1.5" strokeLinecap="round" opacity="0.7" />
          <rect x="6" y="10" width="8" height="2.4" rx="1" fill={color} />
          <rect x="9" y="14.5" width="9" height="2.4" rx="1" fill={color} opacity="0.75" />
        </svg>
      );
    case "store":
      // Stacked boxes on a shelf
      return (
        <svg {...props}>
          <rect x="4" y="11" width="7" height="7" rx="1" fill={color} opacity="0.9" />
          <rect x="13" y="11" width="7" height="7" rx="1" fill={color} opacity="0.65" />
          <rect x="8.5" y="4" width="7" height="7" rx="1" stroke={color} strokeWidth="1.5" fill="none" opacity="0.8" />
          <path d="M3 20.5 H21" stroke={color} strokeWidth="1.5" strokeLinecap="round" opacity="0.7" />
        </svg>
      );
    case "quality":
      // A shield with a check
      return (
        <svg {...props}>
          <path d="M12 3 L19.5 6 V11.5 C19.5 16 16.3 19.4 12 21 C7.7 19.4 4.5 16 4.5 11.5 V6 Z" stroke={color} strokeWidth="1.5" strokeLinejoin="round" fill="none" opacity="0.75" />
          <path d="M8.5 12 L11 14.5 L15.8 9.5" stroke={color} strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" fill="none" />
        </svg>
      );
    case "workforce":
      // Three people and a clock
      return (
        <svg {...props}>
          <circle cx="7" cy="8" r="2.4" fill={color} opacity="0.85" />
          <circle cx="13" cy="7" r="2.6" fill={color} />
          <path d="M2.5 18 a4.5 4.5 0 0 1 9 0 M8.5 17.5 a4.5 4.5 0 0 1 8 -2.5" stroke={color} strokeWidth="1.5" strokeLinecap="round" fill="none" opacity="0.75" />
          <circle cx="18.5" cy="16.5" r="3.5" stroke={color} strokeWidth="1.4" fill="none" />
          <path d="M18.5 14.8 V16.6 L19.8 17.4" stroke={color} strokeWidth="1.3" strokeLinecap="round" />
        </svg>
      );
  }
}
