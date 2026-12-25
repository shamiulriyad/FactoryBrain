import type { ReactNode } from "react";
import { PLACES, UI, num, type Lang, type PlaceId, type Scene } from "@/content/site/dayStory";

/* The factory building with its front wall taken off. The room where the story
   is now is lit, a thread joins the rooms it has passed through, and the sun
   follows the clock. Drawn from the site tokens, so it works in both themes. */

const GROUND = 470;
const ACCENT = "rgb(var(--site-accent))";
const fg = (a: number) => `rgb(var(--site-fg) / ${a})`;

interface Box { x: number; y: number; w: number; h: number }

/** x, y, width and height of each place in the 640 × 500 picture. */
const BOX: Record<PlaceId, Box> = {
  gate: { x: 6, y: 370, w: 118, h: 100 },
  packing: { x: 130, y: 370, w: 130, h: 100 },
  store: { x: 260, y: 370, w: 135, h: 100 },
  medical: { x: 395, y: 370, w: 135, h: 100 },
  sewing: { x: 130, y: 270, w: 265, h: 100 },
  qc: { x: 395, y: 270, w: 135, h: 100 },
  orders: { x: 130, y: 170, w: 130, h: 100 },
  papers: { x: 260, y: 170, w: 135, h: 100 },
  monitoring: { x: 395, y: 170, w: 135, h: 100 },
  manager: { x: 130, y: 70, w: 130, h: 100 },
  home: { x: 546, y: 390, w: 88, h: 80 },
};

/** Where the thread is tied in each place: just above the floor. */
const knot = (p: PlaceId) => ({ x: BOX[p].x + BOX[p].w / 2, y: BOX[p].y + BOX[p].h - 9 });

/** Someone standing with their feet at (x, y). */
function Person({ x, y, main }: { x: number; y: number; main?: boolean }) {
  return (
    <g transform={`translate(${x} ${y})`} className={main ? "story-main" : undefined} fill="currentColor" stroke="none">
      <circle cx="0" cy="-32" r="4.6" />
      <path d="M-6 0V-19a6 6 0 0 1 12 0V0H1.2V-11h-2.4V0Z" />
    </g>
  );
}

/** Someone at a desk or machine, facing right. */
function Seated({ x, y, main }: { x: number; y: number; main?: boolean }) {
  return (
    <g transform={`translate(${x} ${y})`} className={main ? "story-main" : undefined}>
      <circle cx="0" cy="-32" r="4.6" fill="currentColor" stroke="none" />
      <path d="M-5 -7v-12a5 5 0 0 1 10 0l8 3v4l-9 -1v3h7v9h-3.5v-5.500h-7.500Z" fill="currentColor" stroke="none" />
    </g>
  );
}

function Desk({ x, y, screen = true }: { x: number; y: number; screen?: boolean }) {
  return (
    <g transform={`translate(${x} ${y})`}>
      <path d="M0 0V-14H30V0M0 -14H30" />
      {screen && <path d="M12 -30H27V-19H12ZM19.500 -19V-14" />}
    </g>
  );
}

function Machine({ x, y }: { x: number; y: number }) {
  return (
    <g transform={`translate(${x} ${y})`}>
      <path d="M0 0V-13H30V0M0 -13H30" />
      <path d="M8 -13V-27H26V-19H22V-23H14V-13" />
    </g>
  );
}

const box = (x: number, y: number, s = 13) => <rect key={`${x}-${y}`} x={x} y={y - s} width={s} height={s} />;

const CONTENTS: Record<PlaceId, ReactNode> = {
  gate: (
    <>
      <path d="M116 470V426H124V470M116 434H70" strokeWidth="2" />
      <rect x="104" y="440" width="7" height="10" />
      <Person x={92} y={GROUND} main />
    </>
  ),
  packing: (
    <>
      <path d="M142 470V452H190V470M142 452H190" />
      {[146, 160, 174].map((x) => box(x, 451, 11))}
      {[222, 236].map((x) => box(x, 470))}
      {box(229, 456)}
      <Person x={204} y={GROUND} main />
    </>
  ),
  store: (
    <>
      <path d="M270 470V402H336V470M270 424H336M270 447H336" />
      {[278, 292, 306, 320].map((x) => <circle key={x} cx={x + 2} cy="417" r="6" />)}
      {[280, 296, 312].map((x) => <circle key={x} cx={x + 2} cy="440" r="6" />)}
      {[276, 292, 308].map((x) => box(x, 469, 12))}
      <Person x={352} y={GROUND} main />
      <Person x={374} y={GROUND} />
    </>
  ),
  medical: (
    <>
      <path d="M408 470V452H462V470M408 452V442H420V452" />
      <path d="M504 396H512V404H520V412H512V420H504V412H496V404H504Z" />
      <Person x={478} y={GROUND} main />
      <Person x={500} y={GROUND} />
    </>
  ),
  sewing: (
    <>
      {[146, 208, 270, 332].map((x, i) => (
        <g key={x}>
          <Seated x={x} y={370} main={i === 1} />
          <Machine x={x + 12} y={370} />
        </g>
      ))}
      <path d="M150 306H386" strokeDasharray="2 5" />
      <Person x={384} y={370} />
    </>
  ),
  qc: (
    <>
      <path d="M410 370V350H462V370M410 350H462" />
      <path d="M426 349l5 -4h10l5 4 -4 3v0h-12Z" />
      <path d="M436 290V306M430 306H442L446 314H426Z" />
      <Person x={478} y={370} main />
      <path d="M500 312H520V342H500ZM504 320H516M504 327H516M504 334H511" />
    </>
  ),
  orders: (
    <>
      <Seated x={146} y={270} main />
      <Desk x={156} y={270} />
      <Seated x={204} y={270} />
      <Desk x={214} y={270} />
      <path d="M222 202H246V218H222ZM222 202L234 211 246 202" />
    </>
  ),
  papers: (
    <>
      <Seated x={276} y={270} main />
      <Desk x={286} y={270} />
      <path d="M344 270V206H384V270ZM344 227H384M344 248H384M360 217H368M360 238H368M360 259H368" />
      <Person x={332} y={270} />
    </>
  ),
  monitoring: (
    <>
      {[0, 1, 2].map((i) => <rect key={i} x={440 + i * 28} y="196" width="24" height="17" />)}
      {[0, 1, 2].map((i) => <rect key={i} x={440 + i * 28} y="217" width="24" height="17" />)}
      <path d="M444 208l5 -5 4 3 6 -6M472 229h4l3 -6 3 8 3 -4h3" />
      <Seated x={424} y={270} main />
      <path d="M436 270V256H500V270M436 256H500" />
    </>
  ),
  manager: (
    <>
      <path d="M146 98H192V126H146ZM152 104H168M152 111H186M152 118H178" />
      <Seated x={204} y={170} main />
      <Desk x={214} y={170} />
      <Person x={170} y={170} />
    </>
  ),
  home: (
    <>
      <path d="M552 470V424L590 396 628 424V470Z" />
      <path d="M604 436H618V450H604Z" />
      <Person x={580} y={GROUND} main />
    </>
  ),
};

const minutes = (t: string) => Number(t.slice(0, 2)) * 60 + Number(t.slice(3));

export function FactoryCutaway({ scenes, index, lang, className }: { scenes: Scene[]; index: number; lang: Lang; className?: string }) {
  const scene = scenes[index];
  const now = minutes(scene.time);
  const day = Math.min(1, Math.max(0, (now - 390) / (1080 - 390)));
  const night = now > 1080;

  // The rooms the story has passed through, without staying-put steps.
  const trail = scenes.slice(0, index + 1).map((s) => s.place).filter((p, i, all) => p !== all[i - 1]);
  const pts = trail.map(knot);
  const last = pts[pts.length - 1];
  const from = pts[pts.length - 2];

  // The truck stands at the gate when fabric arrives and when the order is loaded.
  const truckHere = scene.id === "fabric-arrives" || scene.id === "gate-count";

  return (
    <svg viewBox="0 0 640 500" className={className} role="img" aria-label={`${UI.picture[lang]} ${num(scene.time, lang)}, ${PLACES[scene.place][lang]}.`} fill="none" strokeWidth="1.3" strokeLinejoin="round" strokeLinecap="round">
      {/* Sky */}
      {night ? (
        <g>
          <path d="M566 36a17 17 0 1 0 14 27 14 14 0 0 1 -14 -27Z" fill={fg(0.7)} />
          {[[40, 60], [96, 28], [318, 44], [382, 96], [470, 34], [500, 112], [610, 110]].map(([x, y]) => <rect key={x} x={x} y={y} width="2.4" height="2.4" fill={fg(0.45)} />)}
        </g>
      ) : (
        <g className="story-move" style={{ transform: `translate(${40 + day * 560}px, ${66 - Math.sin(day * Math.PI) * 38}px)` }}>
          <circle r="22" fill="rgb(var(--v2-lime))" opacity="0.18" />
          <circle r="12" fill="rgb(var(--v2-lime))" />
        </g>
      )}

      <path d={`M0 ${GROUND}H640`} stroke={fg(0.35)} />
      {/* Roof: water tank and stairs head */}
      <path d="M300 170V150H344V170M306 150V132H338V150M470 170V154H512V170" stroke={fg(0.25)} />

      {(Object.keys(BOX) as PlaceId[]).map((p) => {
        const b = BOX[p];
        const lit = p === scene.place;
        const near = !lit && Boolean(scene.also?.includes(p));
        const outside = p === "gate" || p === "home";
        return (
          <g key={p} data-place={p} data-state={lit ? "lit" : near ? "near" : "dim"} className="story-room">
            {!outside && <rect x={b.x} y={b.y} width={b.w} height={b.h} fill="rgb(var(--site-bg))" stroke={fg(0.22)} />}
            <rect className="story-light" x={b.x} y={b.y} width={b.w} height={b.h} />
            <g className="story-things" stroke="currentColor">{CONTENTS[p]}</g>
          </g>
        );
      })}

      {/* The truck */}
      <g className="story-move" style={{ transform: `translateX(${truckHere ? 0 : -60}px)`, opacity: truckHere ? 1 : 0 }} stroke={fg(0.9)}>
        <path d="M34 462H76V430H34ZM34 462H12V446L18 436H34" fill="rgb(var(--site-bg))" />
        <circle cx="24" cy="464" r="6" fill="rgb(var(--site-bg))" />
        <circle cx="62" cy="464" r="6" fill="rgb(var(--site-bg))" />
      </g>

      {/* The thread */}
      {pts.length > 1 && <polyline points={pts.map((q) => `${q.x},${q.y}`).join(" ")} stroke={ACCENT} opacity="0.32" />}
      {from && <path key={scene.id} className="v2-draw" pathLength={100} strokeDasharray="100" d={`M${from.x} ${from.y}L${last.x} ${last.y}`} stroke={ACCENT} strokeWidth="2" />}
      {pts.map((q, i) => (
        <rect key={i} x={q.x - 2.500} y={q.y - 2.500} width="5" height="5" fill="rgb(var(--site-bg))" stroke={ACCENT} />
      ))}
      {/* Labels last, with an edge in the ground colour, so the thread never strikes them out. */}
      {(Object.keys(BOX) as PlaceId[]).map((p) => (
        <text
          key={p}
          className="story-label hidden sm:block"
          data-state={p === scene.place ? "lit" : "dim"}
          x={BOX[p].x + 8}
          y={BOX[p].y + 16}
          fontSize={lang === "bn" ? 11.5 : 10}
          stroke="rgb(var(--site-bg))"
          strokeWidth="3"
          paintOrder="stroke"
        >
          {PLACES[p][lang]}
        </text>
      ))}
      <rect x={last.x - 5} y={last.y - 5} width="10" height="10" fill="rgb(var(--v2-lime))" stroke="rgb(var(--v2-ink))" />
    </svg>
  );
}
