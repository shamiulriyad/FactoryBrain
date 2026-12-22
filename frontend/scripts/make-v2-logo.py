"""Builds the /v2 BunonBrain logo files (SVG) with the wordmark as outlines.

Needs: pip install fonttools brotli uharfbuzz
Font:  the Inter Tight Latin variable woff2 that next/font downloads (find the
       file for "unicode-range:u+00??" in the built CSS under .next/static/media).
Usage: python scripts/make-v2-logo.py <InterTight.woff2> public/v2/brand src/components/v2/wordmark-paths.ts
PNG icons are rendered from bunonbrain-icon.svg afterwards (512, 192, 180, 32).
"""
import io, sys, os, re
import uharfbuzz as hb
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen

FONT, OUT, TSX = sys.argv[1], sys.argv[2], sys.argv[3]
os.makedirs(OUT, exist_ok=True)

INK, PAPER, LIME, WHITE = "#0C0C0C", "#FCFCFC", "#CFDC5A", "#F4F4F2"

# ---- symbol geometry, 48 x 48 box -------------------------------------------------
SPINE = '<rect x="9" y="6" width="6" height="11"/><rect x="9" y="27" width="6" height="15"/>'
BOWLS = 'd="M12 9H25A6.5 6.5 0 0 1 25 22H17M17 22H27A8.5 8.5 0 0 1 27 39H12"'
CORE = 'x="9" y="19" width="6" height="6"'


def symbol(ink, core, dx=0.0, dy=0.0, scale=1.0):
    t = f' transform="translate({dx:g} {dy:g}) scale({scale:g})"' if (dx or dy or scale != 1) else ""
    return (
        f'<g{t}><g fill="{ink}">{SPINE}</g>'
        f'<path {BOWLS} fill="none" stroke="{ink}" stroke-width="6"/>'
        f'<rect {CORE} fill="{core}"/></g>'
    )


# ---- wordmark outlines -------------------------------------------------------------
_f = TTFont(FONT)
_f.flavor = None                      # woff2 -> plain sfnt, which HarfBuzz can read
_b = io.BytesIO()
_f.save(_b)
raw = _b.getvalue()
SIZE = 33.0          # font size in symbol units (48 = symbol box)
TRACK = -0.03        # letter spacing, em
GAP = 9.0            # symbol box to wordmark


def outline(text, weight, x0, baseline):
    f = TTFont(io.BytesIO(raw))
    upm = f["head"].unitsPerEm
    inst = instantiateVariableFont(f, {"wght": weight}, inplace=False)
    gs = inst.getGlyphSet()
    order = inst.getGlyphOrder()
    face = hb.Face(raw)
    font = hb.Font(face)
    font.set_variations({"wght": weight})
    buf = hb.Buffer()
    buf.add_str(text)
    buf.guess_segment_properties()
    hb.shape(font, buf, {"kern": True, "liga": True})
    s = SIZE / upm
    x = x0
    paths = []
    for info, pos in zip(buf.glyph_infos, buf.glyph_positions):
        name = order[info.codepoint]
        pen = SVGPathPen(gs)
        tp = TransformPen(pen, (s, 0, 0, -s, x + pos.x_offset * s, baseline - pos.y_offset * s))
        gs[name].draw(tp)
        d = re.sub(r"-?\d+\.\d+", lambda m: f"{float(m.group()):.2f}".rstrip("0").rstrip("."), pen.getCommands())
        if d:
            paths.append(d)
        x += pos.x_advance * s + TRACK * SIZE
    cap = inst["OS/2"].sCapHeight * s
    return " ".join(paths), x - TRACK * SIZE, cap


# vertical: centre the capitals on the B (which spans y 6..42, centre 24)
probe_cap = outline("B", 600, 0, 0)[2]
BASE = 24 + probe_cap / 2
x_start = 48 + GAP - 6          # the symbol box has 6 units of air on its right side
d1, x_mid, _ = outline("Bunon", 600, x_start, BASE)
d2, x_end, _ = outline("Brain", 400, x_mid + TRACK * SIZE, BASE)
WIDTH = round(x_end + 6, 2)


def lockup(ink, core, word):
    return (
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {WIDTH} 48" role="img" aria-label="BunonBrain">'
        f'<title>BunonBrain</title>{symbol(ink, core)}'
        f'<path fill="{word}" d="{d1}"/><path fill="{word}" d="{d2}"/></svg>'
    )


def sym_file(ink, core):
    return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48" role="img" aria-label="BunonBrain"><title>BunonBrain</title>{symbol(ink, core)}</svg>'


def icon(bg=INK, ink=WHITE, core=LIME):
    # app icon / favicon: rounded tile, symbol a little larger than its box
    return (
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48" role="img" aria-label="BunonBrain">'
        f'<title>BunonBrain</title><rect width="48" height="48" rx="11" fill="{bg}"/>{symbol(ink, core, 24 - 23.75 * 0.72, 24 - 24 * 0.72, 0.72)}</svg>'
    )


files = {
    "bunonbrain-logo.svg": lockup(INK, LIME, INK),                 # white background
    "bunonbrain-logo-white.svg": lockup(WHITE, LIME, WHITE),       # dark background
    "bunonbrain-logo-black.svg": lockup(INK, INK, INK),            # monochrome
    "bunonbrain-logo-mono-white.svg": lockup("#FFFFFF", "#FFFFFF", "#FFFFFF"),
    "bunonbrain-symbol.svg": sym_file(INK, LIME),
    "bunonbrain-symbol-white.svg": sym_file(WHITE, LIME),
    "bunonbrain-symbol-black.svg": sym_file(INK, INK),
    "bunonbrain-icon.svg": icon(),
    "bunonbrain-icon-lime.svg": icon(LIME, INK, INK),
}
for name, svg in files.items():
    open(os.path.join(OUT, name), "w", encoding="utf-8").write(svg)
    print(name, len(svg))

# The React component gets the same outlines, so the logo never depends on a font loading.
open(TSX, "w", encoding="utf-8").write(
    "// Generated from Inter Tight (600 / 400, -0.03em) by frontend/scripts/make-v2-logo.py; do not edit by hand.\n"
    f"export const WORDMARK_WIDTH = {WIDTH};\n"
    f'export const WORDMARK_BUNON = "{d1}";\n'
    f'export const WORDMARK_BRAIN = "{d2}";\n'
)
print("width", WIDTH)
