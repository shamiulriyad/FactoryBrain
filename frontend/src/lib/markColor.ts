/**
 * A data colour (an agent, a brain layer, a kind of record) that reads on both
 * themes. The palettes were picked for the dark ground; on light the same hue is
 * mixed with ink until it is legible (--mark-keep in globals.css). On dark it is
 * the colour itself. `alpha` gives a tint of it.
 */
export function markColor(hex: string, alpha?: number): string {
  const c = `color-mix(in srgb, ${hex} var(--mark-keep), #0C0C0C)`;
  return alpha === undefined ? c : `color-mix(in srgb, ${c} ${Math.round(alpha * 1000) / 10}%, transparent)`;
}
