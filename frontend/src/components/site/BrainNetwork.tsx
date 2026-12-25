import { LAYERS, PARTS, WIRES, type LayerId } from "@/content/site/brain";
import { cn } from "@/lib/cn";
import { markColor } from "@/lib/markColor";

/**
 * BunonBrain drawn as one brain: the 18 parts on a ring, grouped into five
 * layers, wired into the core exactly as the API's brain map wires them.
 * Pure SVG with CSS-only motion (off under prefers-reduced-motion), meant
 * for an ink ground, or white in light mode. Decorative: the parts are listed as text next to it.
 */

const W = 760;
const H = 600;
const CX = W / 2;
const CY = H / 2;
const R = 196;
const CORE = 64;

/** Ring slots: each layer gets consecutive slots with one empty slot between layers. */
const ORDER: LayerId[] = ["senses", "memory", "thinking", "actions", "guard"];
const SLOTS = PARTS.length + ORDER.length;
const STEP = 360 / SLOTS;

const POS = (() => {
  const pos = new Map<string, { x: number; y: number; deg: number }>();
  const sensesCount = PARTS.filter((p) => p.layer === "senses").length;
  let slot = 0;
  for (const layer of ORDER) {
    for (const p of PARTS.filter((q) => q.layer === layer)) {
      // Senses centred on the left (270°), the rest following clockwise.
      const deg = 270 + (slot - (sensesCount - 1) / 2) * STEP;
      const rad = (deg * Math.PI) / 180;
      pos.set(p.id, { x: CX + R * Math.sin(rad), y: CY - R * Math.cos(rad), deg: ((deg % 360) + 360) % 360 });
      slot++;
    }
    slot++; // gap between layers
  }
  return pos;
})();

const colorOf = (layer: LayerId) => markColor(LAYERS.find((l) => l.id === layer)!.color);
const partOf = (id: string) => PARTS.find((p) => p.id === id);
const round = (n: number) => Math.round(n * 10) / 10;

/** Point on the core's edge, on the way to (x, y). */
function coreEdge(x: number, y: number) {
  const dx = x - CX;
  const dy = y - CY;
  const d = Math.hypot(dx, dy);
  return { x: CX + (dx / d) * CORE, y: CY + (dy / d) * CORE };
}

function wirePath(from: string, to: string) {
  if (from === "core" || to === "core") {
    const node = POS.get(from === "core" ? to : from)!;
    const edge = coreEdge(node.x, node.y);
    const [a, b] = from === "core" ? [edge, node] : [node, edge];
    return `M${round(a.x)} ${round(a.y)} L${round(b.x)} ${round(b.y)}`;
  }
  const a = POS.get(from)!;
  const b = POS.get(to)!;
  // Bow the wire towards the centre so it stays inside the ring.
  const mx = (a.x + b.x) / 2;
  const my = (a.y + b.y) / 2;
  const cx = CX + (mx - CX) * 0.35;
  const cy = CY + (my - CY) * 0.35;
  return `M${round(a.x)} ${round(a.y)} Q${round(cx)} ${round(cy)} ${round(b.x)} ${round(b.y)}`;
}

export function BrainNetwork({
  active = null,
  showRoles = false,
  crossWires = true,
  className,
  title = "BunonBrain: one brain for the whole factory",
}: {
  /** Highlight one layer and dim the rest. */
  active?: LayerId | null;
  /** Show the brain metaphor ("Eyes", "Nerves"…) under each part. */
  showRoles?: boolean;
  /** Draw the wires between parts (thinking → actions); off keeps the drawing calmer. */
  crossWires?: boolean;
  className?: string;
  title?: string;
}) {
  const dim = (layer: LayerId | "core") => active !== null && layer !== active && layer !== "core";
  return (
    <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={title} className={cn("h-auto w-full", className)}>
      <defs>
        <radialGradient id="bb-core" cx="50%" cy="45%" r="60%">
          <stop offset="0" stopColor="#1E4A6E" className="light:[stop-color:#FFFFFF]" />
          <stop offset="1" stopColor="#0E2236" className="light:[stop-color:#EEF1D6]" />
        </radialGradient>
        <radialGradient id="bb-glow" cx="50%" cy="50%" r="50%">
          <stop offset="0" stopColor="#34D399" className="light:[stop-color:#CFDC5A]" stopOpacity="0.28" />
          <stop offset="1" stopColor="#34D399" className="light:[stop-color:#CFDC5A]" stopOpacity="0" />
        </radialGradient>
      </defs>

      {/* faint orbit rings */}
      <circle cx={CX} cy={CY} r={R} fill="none" stroke="rgb(var(--site-fg))" strokeOpacity="0.07" />
      <circle cx={CX} cy={CY} r={R * 0.62} fill="none" stroke="rgb(var(--site-fg))" strokeOpacity="0.05" strokeDasharray="2 6" />
      <circle cx={CX} cy={CY} r={CORE * 2.4} fill="url(#bb-glow)" />

      {/* wires */}
      {WIRES.filter((w) => crossWires || w.from === "core" || w.to === "core").map((w) => {
        const fromPart = partOf(w.from);
        const toPart = partOf(w.to);
        const layer = (w.from === "core" ? toPart : fromPart)!.layer;
        const toLayer = toPart?.layer;
        const cross = w.from !== "core" && w.to !== "core";
        const faded = active !== null && layer !== active && toLayer !== active;
        return (
          <g key={`${w.from}-${w.to}`} className="transition-opacity duration-300" opacity={faded ? 0.12 : 1}>
            <path d={wirePath(w.from, w.to)} fill="none" stroke={colorOf(layer)} strokeOpacity={cross ? 0.28 : 0.22} strokeWidth="1.4" />
            <path
              d={wirePath(w.from, w.to)}
              fill="none"
              stroke={colorOf(layer)}
              strokeOpacity="0.9"
              strokeWidth="2"
              strokeLinecap="round"
              strokeDasharray="3 15"
              className={cross ? "bb-flow bb-flow-slow" : "bb-flow"}
            />
          </g>
        );
      })}

      {/* core */}
      <circle cx={CX} cy={CY} r={CORE + 14} fill="none" stroke="#34D399" strokeOpacity="0.35" className="bb-core-pulse light:stroke-[#8C9820]" style={{ transformOrigin: `${CX}px ${CY}px` }} />
      <circle cx={CX} cy={CY} r={CORE} fill="url(#bb-core)" stroke="#34D399" strokeOpacity="0.55" strokeWidth="1.5" className="light:stroke-[#8C9820]" />
      <circle cx={CX} cy={CY} r={CORE - 12} fill="none" stroke="rgb(var(--site-fg))" strokeOpacity="0.08" />
      <text x={CX} y={CY - 2} textAnchor="middle" fontSize="17" fontWeight="600" fill="rgb(var(--site-fg))" fontFamily="var(--font-heading), sans-serif">
        BunonBrain
      </text>
      <text x={CX} y={CY + 18} textAnchor="middle" fontSize="10.5" letterSpacing="2" fill="#6EE7B7" className="light:fill-[#5F6711]" fontFamily="var(--font-plex-mono), monospace">
        CORE
      </text>

      {/* parts */}
      {PARTS.map((p) => {
        const { x, y, deg } = POS.get(p.id)!;
        const color = colorOf(p.layer);
        const sin = Math.sin((deg * Math.PI) / 180);
        const cos = Math.cos((deg * Math.PI) / 180);
        const anchor = sin > 0.2 ? "start" : sin < -0.2 ? "end" : "middle";
        const lx = x + sin * 16;
        const ly = y - cos * 16 + (anchor === "middle" ? (cos > 0 ? -6 : 14) : 4);
        return (
          <g key={p.id} className="transition-opacity duration-300" opacity={dim(p.layer) ? 0.25 : 1}>
            <circle cx={x} cy={y} r="13" fill={color} fillOpacity="0.14" />
            <circle cx={x} cy={y} r="6.5" fill={color} stroke="#0B1B2D" strokeWidth="2" className="light:stroke-white" />
            <text x={lx} y={ly} textAnchor={anchor} fontSize="13.5" fontWeight="500" fill="rgb(var(--site-fg))" fillOpacity="0.92" fontFamily="var(--font-plex), sans-serif">
              {p.name}
            </text>
            {showRoles && (
              <text x={lx} y={ly + 15} textAnchor={anchor} fontSize="10.5" letterSpacing="0.6" fill={color} fontFamily="var(--font-plex-mono), monospace">
                {p.role.toUpperCase()}
              </text>
            )}
          </g>
        );
      })}
    </svg>
  );
}

/** Colour key for the five layers, as text (so colour is never the only cue). */
export function LayerLegend({ className, tone = "dark" }: { className?: string; tone?: "dark" | "light" }) {
  return (
    <ul className={cn("flex flex-wrap gap-x-5 gap-y-2 text-[0.82rem]", tone === "dark" ? "text-site-fg/75" : "text-brand-body", className)}>
      {LAYERS.map((l) => (
        <li key={l.id} className="inline-flex items-center gap-2">
          <span aria-hidden className="size-2.5 rounded-full" style={{ background: markColor(l.color) }} />
          {l.name}
        </li>
      ))}
    </ul>
  );
}
