import type { Metadata } from "next";
import { Download } from "lucide-react";
import { Header } from "@/components/v2/Header";
import { BrandLogo, BrandSymbol } from "@/components/v2/BrandMark";
import { Corners, Kicker } from "@/components/v2/ui";

export const metadata: Metadata = {
  title: "BunonBrain · Brand identity",
  description: "The BunonBrain logo system: symbol, wordmark, colours, and files for the web, the app and documents.",
  robots: { index: false, follow: true },
};

const TAGLINE = "Intelligence for the garment industry.";

const VERSIONS = [
  { name: "Primary · dark background", bg: "bg-[rgb(var(--v2-ink))]", tone: "onDark" as const, file: "bunonbrain-logo-white.svg", text: "" },
  { name: "Primary · white background", bg: "bg-[#FCFCFC]", tone: "onLight" as const, file: "bunonbrain-logo.svg", text: "" },
  { name: "Monochrome · black", bg: "bg-[#ECECEC]", tone: "mono" as const, file: "bunonbrain-logo-black.svg", text: "text-[#0C0C0C]" },
  { name: "Monochrome · white", bg: "bg-[#1A1A1A]", tone: "mono" as const, file: "bunonbrain-logo-mono-white.svg", text: "text-white" },
];

const COLORS = [
  { name: "Ink", hex: "#0C0C0C", rgb: "12 12 12", use: "Backgrounds, the logo on white", cls: "bg-[#0C0C0C] text-white" },
  { name: "Lime", hex: "#CFDC5A", rgb: "207 220 90", use: "The core square, one accent per view", cls: "bg-[#CFDC5A] text-[#0C0C0C]" },
  { name: "White", hex: "#F4F4F2", rgb: "244 244 242", use: "The logo and text on ink", cls: "bg-[#F4F4F2] text-[#0C0C0C]" },
  { name: "Paper", hex: "#ECECEC", rgb: "236 236 236", use: "Light sections and documents", cls: "bg-[#ECECEC] text-[#0C0C0C]" },
];

const FILES = [
  ["Logo · white background", "bunonbrain-logo.svg"],
  ["Logo · dark background", "bunonbrain-logo-white.svg"],
  ["Logo · monochrome black", "bunonbrain-logo-black.svg"],
  ["Logo · monochrome white", "bunonbrain-logo-mono-white.svg"],
  ["Symbol · white background", "bunonbrain-symbol.svg"],
  ["Symbol · dark background", "bunonbrain-symbol-white.svg"],
  ["Symbol · monochrome", "bunonbrain-symbol-black.svg"],
  ["App icon · SVG", "bunonbrain-icon.svg"],
  ["App icon · 512 px PNG", "bunonbrain-icon-512.png"],
  ["App icon · lime, 512 px PNG", "bunonbrain-icon-lime-512.png"],
  ["Apple touch icon · 180 px", "apple-touch-icon.png"],
  ["Favicon · 32 px", "favicon-32.png"],
];

/** The symbol on its 48-unit grid, with the three parts named. */
function Construction() {
  return (
    <svg viewBox="-4 -4 108 58" className="h-auto w-full" role="img" aria-label="The symbol on its grid: the spine, two bowls and the lime core">
      <defs>
        <pattern id="u" width="3" height="3" patternUnits="userSpaceOnUse">
          <path d="M3 0H0V3" fill="none" stroke="#000" strokeOpacity="0.08" strokeWidth="0.15" />
        </pattern>
      </defs>
      <rect x="0" y="0" width="48" height="48" fill="url(#u)" stroke="#000" strokeOpacity="0.2" strokeWidth="0.2" />
      <g opacity="0.92">
        <g fill="#0C0C0C">
          <rect x="9" y="6" width="6" height="11" />
          <rect x="9" y="27" width="6" height="15" />
        </g>
        <path d="M12 9H25A6.5 6.5 0 0 1 25 22H17M17 22H27A8.5 8.5 0 0 1 27 39H12" fill="none" stroke="#0C0C0C" strokeWidth="6" />
        <rect x="9" y="19" width="6" height="6" fill="#CFDC5A" />
      </g>
      {/* guides */}
      <g fill="none" stroke="#9CA83A" strokeWidth="0.2" strokeDasharray="0.8 0.8">
        <circle cx="25" cy="15.5" r="6.5" />
        <circle cx="27" cy="30.5" r="8.5" />
        <line x1="0" y1="22" x2="48" y2="22" />
      </g>
      {/* labels */}
      <g fontFamily="var(--font-plex-mono), monospace" fontSize="2" fill="#0C0C0C" letterSpacing="0.15">
        <line x1="15.5" y1="22" x2="54" y2="22" stroke="#0C0C0C" strokeWidth="0.15" />
        <text x="55" y="22.7">CORE · 1 SQUARE = 6 UNITS</text>
        <line x1="12" y1="11" x2="54" y2="11" stroke="#0C0C0C" strokeWidth="0.15" strokeOpacity="0.4" />
        <text x="55" y="11.7" fillOpacity="0.6">SPINE · THE WARP THREAD</text>
        <line x1="36" y1="33" x2="54" y2="33" stroke="#0C0C0C" strokeWidth="0.15" strokeOpacity="0.4" />
        <text x="55" y="33.7" fillOpacity="0.6">BOWLS · 6.5 OVER 8.5 RADIUS</text>
        <text x="0" y="51.5" fillOpacity="0.45">48 × 48 UNIT GRID · STROKE 6</text>
      </g>
    </svg>
  );
}

export default function BrandPage() {
  return (
    <>
      <Header />
      <main id="main">
        {/* 01 · Cover */}
        <section className="relative overflow-hidden border-b border-white/10">
          <div className="mx-auto flex min-h-[78svh] max-w-[1440px] flex-col px-6 pb-10 pt-32 lg:px-10">
            <div className="v2-mono flex justify-between text-[0.62rem] text-white/50">
              <Kicker>Brand identity · 2026</Kicker>
              <p className="hidden sm:block">Logo system · v1</p>
            </div>
            <div className="my-auto flex flex-col items-start gap-6 py-16">
              <div className="relative max-w-full border border-[rgb(var(--v2-lime))]/40 p-6 sm:p-10">
                <Corners />
                <BrandLogo height={88} tone="onDark" className="h-auto max-w-full" />
              </div>
              <p className="v2-mono text-[0.68rem] text-white/60">{TAGLINE}</p>
            </div>
            <p className="max-w-[40rem] text-[1.05rem] font-light leading-relaxed text-white/60">
              A geometric B whose spine is cut by one lime square: <span className="text-white">the core</span>, where every thread of the factory meets.
              Machines, people, records and documents come in; one clear decision goes out. The same square marks corners and frames across the
              interface, so the logo and the product speak one language.
            </p>
          </div>
        </section>

        {/* 02 · Construction */}
        <section className="bg-[#FCFCFC] text-[rgb(var(--v2-ink))]">
          <div className="mx-auto grid max-w-[1440px] items-center gap-12 px-6 py-24 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)] lg:px-10">
            <div>
              <Kicker dark={false}>01 · The symbol</Kicker>
              <h1 className="mt-5 text-[2.2rem] font-light leading-[1.1] tracking-[-0.02em] sm:text-[2.8rem]">
                One thread in the spine.
                <span className="block text-black/45">One core where it all meets.</span>
              </h1>
              <ul className="mt-8 space-y-4 text-[0.9rem] leading-relaxed text-black/60">
                <li>
                  <span className="text-black">The spine</span> is the warp, the thread every garment is built on. It is cut where the bowls meet, like a
                  thread passing under a crossing one.
                </li>
                <li>
                  <span className="text-black">The bowls</span> are drawn with one stroke on a 48-unit grid, the lower one wider, so the B stands firm.
                </li>
                <li>
                  <span className="text-black">The core</span> is a single lime square: the brain. It is the only colour in the mark and the only place
                  lime is used in the logo.
                </li>
              </ul>
            </div>
            <div className="relative border border-black/10 bg-white p-6 sm:p-10">
              <Corners />
              <Construction />
            </div>
          </div>
        </section>

        {/* 03 · Versions */}
        <section>
          <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10">
            <Kicker>02 · Logo versions</Kicker>
            <h2 className="mt-5 text-[2rem] font-light leading-[1.15] tracking-[-0.02em] sm:text-[2.5rem]">
              Primary, white, <span className="v2-lime">monochrome.</span>
            </h2>
            <ul className="mt-12 grid gap-3 md:grid-cols-2">
              {VERSIONS.map((v) => (
                <li key={v.name} className={`relative flex min-h-[15rem] flex-col justify-between border border-white/10 p-6 ${v.bg} ${v.text}`}>
                  <p className={`v2-mono text-[0.58rem] ${v.tone === "onLight" || v.text.includes("0C0C0C") ? "text-black/50" : "text-white/50"}`}>{v.name}</p>
                  <div className="flex flex-1 items-center justify-center py-8">
                    <BrandLogo height={64} tone={v.tone} className="h-auto max-w-full" />
                  </div>
                  <a href={`/v2/brand/${v.file}`} download className={`v2-mono inline-flex min-h-9 items-center gap-2 self-start text-[0.58rem] ${v.tone === "onLight" || v.text.includes("0C0C0C") ? "text-black/60 hover:text-black" : "text-white/60 hover:text-white"}`}>
                    <Download size={12} aria-hidden /> SVG
                  </a>
                </li>
              ))}
            </ul>
          </div>
        </section>

        {/* 04 · Symbol and app icon */}
        <section className="bg-[rgb(var(--v2-paper))] text-[rgb(var(--v2-ink))]">
          <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10">
            <Kicker dark={false}>03 · Symbol, app icon, favicon</Kicker>
            <h2 className="mt-5 text-[2rem] font-light leading-[1.15] tracking-[-0.02em] sm:text-[2.5rem]">Clear at every size.</h2>
            <div className="mt-12 grid grid-cols-1 gap-10 lg:grid-cols-2">
              <div className="flex flex-wrap items-end gap-6 bg-white p-6 sm:p-8">
                {[512, 96, 48, 32, 16].map((s) => (
                  <figure key={s} className="flex flex-col items-center gap-2">
                    {/* eslint-disable-next-line @next/next/no-img-element */}
                    <img src="/v2/brand/bunonbrain-icon.svg" alt={`BunonBrain app icon at ${s} pixels`} width={Math.min(s, 160)} height={Math.min(s, 160)} />
                    <figcaption className="v2-mono text-[0.55rem] text-black/45">{s === 512 ? "512 (shown 160)" : s} px</figcaption>
                  </figure>
                ))}
                <figure className="flex flex-col items-center gap-2">
                  {/* eslint-disable-next-line @next/next/no-img-element */}
                  <img src="/v2/brand/bunonbrain-icon-lime.svg" alt="BunonBrain app icon, lime version" width={96} height={96} />
                  <figcaption className="v2-mono text-[0.55rem] text-black/45">Lime tile</figcaption>
                </figure>
              </div>
              <div className="space-y-6">
                {/* A browser tab, to show the favicon in place */}
                <div className="overflow-hidden border border-black/10 bg-[#DEDEDE]">
                  <div className="flex items-end gap-1 px-3 pt-2">
                    <div className="flex items-center gap-2 rounded-t-md bg-white px-3 py-2 text-[0.75rem]">
                      {/* eslint-disable-next-line @next/next/no-img-element */}
                      <img src="/v2/brand/bunonbrain-icon.svg" alt="" width={16} height={16} />
                      BunonBrain · Factory Brain
                    </div>
                  </div>
                  <div className="h-16 bg-white" />
                </div>
                <div className="flex flex-wrap items-center gap-5 bg-[rgb(var(--v2-ink))] p-6 sm:gap-8 sm:p-8">
                  <BrandSymbol size={72} tone="onDark" />
                  <BrandSymbol size={40} tone="onDark" />
                  <BrandSymbol size={24} tone="onDark" />
                  <BrandSymbol size={16} tone="onDark" />
                  <p className="v2-mono ml-auto text-[0.55rem] text-white/50">Smallest: 16 px</p>
                </div>
                <div className="flex flex-wrap items-center gap-5 bg-white p-6 sm:gap-8 sm:p-8">
                  <BrandSymbol size={72} tone="onLight" />
                  <BrandSymbol size={40} tone="onLight" />
                  <BrandSymbol size={24} tone="mono" />
                  <BrandSymbol size={16} tone="mono" />
                  <p className="v2-mono ml-auto text-[0.55rem] text-black/45">Logo: 20 px high at least</p>
                </div>
              </div>
            </div>
          </div>
        </section>

        {/* 05 · Clear space, colour, type */}
        <section>
          <div className="mx-auto grid max-w-[1440px] gap-14 px-6 py-24 lg:grid-cols-2 lg:px-10">
            <div>
              <Kicker>04 · Clear space</Kicker>
              <p className="mt-5 max-w-[30rem] text-[0.9rem] leading-relaxed text-white/55">
                Keep space around the logo equal to a third of its height, the size of the upper bowl, on every side. Nothing else enters that frame.
              </p>
              <div className="mt-8 inline-block border border-dashed border-[rgb(var(--v2-lime))]/60 p-[17px]">
                <div className="outline outline-1 outline-white/10">
                  <BrandLogo height={50} tone="onDark" />
                </div>
              </div>
              <p className="v2-mono mt-3 text-[0.55rem] text-white/40">Dashed frame = clear space · ⅓ of the logo height</p>
            </div>
            <div>
              <Kicker>05 · Typography</Kicker>
              <p className="mt-6 text-[2.6rem] leading-none tracking-[-0.03em]">
                <span className="font-semibold">Bunon</span>Brain
              </p>
              <p className="mt-3 text-[0.9rem] text-white/55">Wordmark: Inter Tight, 600 and 400, letter spacing −3%. Headings: Inter Tight 300.</p>
              <p className="v2-mono mt-6 text-[0.75rem] text-white/80">Labels · IBM Plex Mono</p>
              <p className="mt-1 text-[0.9rem] text-white/55">Small labels, tags and figures, in capitals.</p>
            </div>
          </div>
          <div className="mx-auto max-w-[1440px] px-6 pb-24 lg:px-10">
            <Kicker>06 · Colour</Kicker>
            <ul className="mt-8 grid grid-cols-2 gap-3 lg:grid-cols-4">
              {COLORS.map((c) => (
                <li key={c.hex} className={`flex min-h-[11rem] flex-col justify-between border border-white/10 p-5 ${c.cls}`}>
                  <p className="text-[1.1rem]">{c.name}</p>
                  <div className="v2-mono space-y-1 text-[0.55rem] opacity-70">
                    <p>{c.hex}</p>
                    <p>RGB {c.rgb}</p>
                    <p className="normal-case tracking-normal">{c.use}</p>
                  </div>
                </li>
              ))}
            </ul>
          </div>
        </section>

        {/* 06 · Use it right + files */}
        <section className="bg-[#FCFCFC] text-[rgb(var(--v2-ink))]">
          <div className="mx-auto grid max-w-[1440px] gap-14 px-6 py-24 lg:grid-cols-2 lg:px-10">
            <div>
              <Kicker dark={false}>07 · Use it right</Kicker>
              <ul className="mt-6 divide-y divide-black/10 border-y border-black/10 text-[0.9rem]">
                {[
                  "Keep the core lime, or the same colour as the B in monochrome. Never another colour.",
                  "Do not stretch, rotate or outline the logo, and do not add shadows, glows or gradients.",
                  "On photos, place the white logo on a dark, quiet area, or use the app icon tile.",
                  "Do not rebuild the wordmark in another typeface. Use the files below.",
                ].map((t, i) => (
                  <li key={i} className="flex gap-4 py-3">
                    <span className="v2-mono pt-1 text-[0.55rem] text-black/40">{String(i + 1).padStart(2, "0")}</span>
                    <span className="text-black/70">{t}</span>
                  </li>
                ))}
              </ul>
            </div>
            <div>
              <Kicker dark={false}>08 · Files</Kicker>
              <ul className="mt-6 grid gap-x-6 sm:grid-cols-2">
                {FILES.map(([label, file]) => (
                  <li key={file} className="border-b border-black/10">
                    <a href={`/v2/brand/${file}`} download className="flex min-h-11 items-center justify-between gap-3 text-[0.84rem] text-black/75 hover:text-black">
                      {label}
                      <Download size={13} aria-hidden className="shrink-0 text-black/40" />
                    </a>
                  </li>
                ))}
              </ul>
            </div>
          </div>
        </section>

        <footer className="mx-auto flex max-w-[1440px] flex-wrap items-center justify-between gap-4 px-6 py-8 lg:px-10">
          <BrandLogo height={26} tone="onDark" />
          <p className="v2-mono text-[0.55rem] text-white/40">© {new Date().getFullYear()} BunonBrain · Dhaka · {TAGLINE}</p>
        </footer>
      </main>
    </>
  );
}
