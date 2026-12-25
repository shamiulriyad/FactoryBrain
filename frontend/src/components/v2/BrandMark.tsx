import { WORDMARK_BRAIN, WORDMARK_BUNON, WORDMARK_WIDTH } from "./wordmark-paths";

/**
 * The BunonBrain mark for the new design.
 *
 * A geometric B whose spine is cut by one lime square: the core, where every
 * thread of the factory (machines, people, records, documents) meets. The
 * same lime square marks corners and frames across the interface.
 * Drawn on a 48-unit box; the wordmark is Inter Tight 600 / 400 as outlines,
 * so it looks the same before any font loads.
 */
/** "auto" follows the light or dark theme; the others are for grounds that never change. */
export type BrandTone = "auto" | "onDark" | "onLight" | "mono";

const LIME = "#CFDC5A";
const COLORS: Record<BrandTone, { ink: string; core: string }> = {
  auto: { ink: "var(--fg-primary)", core: LIME },
  onDark: { ink: "#F4F4F2", core: LIME },
  onLight: { ink: "#0C0C0C", core: LIME },
  mono: { ink: "currentColor", core: "currentColor" },
};

function SymbolShapes({ ink, core }: { ink: string; core: string }) {
  return (
    <>
      <g fill={ink}>
        <rect x="9" y="6" width="6" height="11" />
        <rect x="9" y="27" width="6" height="15" />
      </g>
      <path d="M12 9H25A6.5 6.5 0 0 1 25 22H17M17 22H27A8.5 8.5 0 0 1 27 39H12" fill="none" stroke={ink} strokeWidth="6" />
      <rect x="9" y="19" width="6" height="6" fill={core} />
    </>
  );
}

/** The symbol alone (favicon, app icon, small spaces). */
export function BrandSymbol({ size = 32, tone = "onDark", className, title }: { size?: number; tone?: BrandTone; className?: string; title?: string }) {
  const c = COLORS[tone];
  return (
    <svg viewBox="0 0 48 48" width={size} height={size} className={className} role={title ? "img" : undefined} aria-label={title} aria-hidden={title ? undefined : true}>
      <SymbolShapes {...c} />
    </svg>
  );
}

/** The horizontal logo: symbol and wordmark. `height` is the symbol box height in px. */
export function BrandLogo({ height = 32, tone = "onDark", className, title = "BunonBrain" }: { height?: number; tone?: BrandTone; className?: string; title?: string }) {
  const c = COLORS[tone];
  return (
    <svg viewBox={`0 0 ${WORDMARK_WIDTH} 48`} height={height} width={(height * WORDMARK_WIDTH) / 48} className={className} role="img" aria-label={title}>
      <SymbolShapes {...c} />
      <path d={WORDMARK_BUNON} fill={c.ink} />
      <path d={WORDMARK_BRAIN} fill={c.ink} />
    </svg>
  );
}
