"use client";

// Video test: pick a recorded floor video and the project's own pose model
// finds and follows every person in it, says who is working and who shows no
// work movement, and sends those signals to the monitoring room. Everything
// runs in this browser (lib/floorVision); the video itself is never uploaded.
// The video plays only as fast as the model can follow, so slow computers see
// the same result, later. Signals are stored as SIMULATED: a recording is not
// the live floor.

import Link from "next/link";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Activity, CircleStop, Film, Play, ScanLine, Send, Users } from "lucide-react";
import { Badge, type BadgeTone } from "@/components/ui/Badge";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { FilterSelect } from "@/components/ui/Field";
import { Panel } from "@/components/ui/Panel";
import { useMyFactories } from "@/components/workers/shared";
import { apiJson, errorMessage, isApiError } from "@/lib/api";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { MON, qs, type MonitoringCamera } from "@/lib/monitoring";
import { useResource } from "@/lib/useResource";
import { FloorTracker, type Person, type Signal, type Why, type WorkState } from "@/lib/floorVision/work";
import type { FromWorker, ToWorker } from "@/lib/floorVision/pose.worker";

/** One look at the picture per this many video seconds: enough for hands, light enough for most computers. */
const STEP = 0.2;
const MAX_SIGNALS = 500;
const SEND_BATCH = 5;

const STATE: Record<WorkState, { label: string; tone: BadgeTone; color: string }> = {
  WORKING: { label: "Working", tone: "success", color: "#22c55e" },
  NO_WORK_MOVEMENT: { label: "No work movement", tone: "danger", color: "#ef4444" },
  WALKING: { label: "Walking", tone: "info", color: "#38bdf8" },
  UNCLEAR: { label: "Can't tell", tone: "neutral", color: "#94a3b8" }
};
const WHY: Record<Why, string> = {
  hands: "Hands are moving",
  steady: "Head down over the work, hands in place",
  still: "Hands and body are still",
  walking: "Moving across the floor",
  new: "Just appeared",
  far: "Too far from the camera",
  hidden: "Hands not visible",
  settling: "Watching for movement"
};

/** Recorded floors to try the detector on (public/samples), for visitors without a video of their own. */
const SAMPLES = [
  { id: "sewing-operator", title: "Sewing operator", look: "One operator picks up a piece and sews it.", seconds: 19 },
  { id: "folding-table", title: "Folding table", look: "One worker folds at the front, others are further back.", seconds: 27 },
  { id: "busy-line", title: "Busy sewing line", look: "People close together, partly hidden by machines.", seconds: 16 }
] as const;
const sampleUrl = (id: string) => `/samples/${id}.mp4`;

type Phase = "idle" | "loading" | "running" | "done";
type Sending = { sent: number; waiting: number; error: string | null };

function signalText(s: Signal): string {
  if (s.kind === "PERSON_DETECTED") return `Person ${s.personId} came into view`;
  if (s.kind === "PERSON_LOST") return `Person ${s.personId} left the view`;
  return s.state === "NO_WORK_MOVEMENT" ? `Person ${s.personId}: no work movement, check in person` : `Person ${s.personId}: ${STATE[s.state!].label.toLowerCase()}`;
}

export function VideoTest() {
  const canSend = useCan(P.MonitoringSimulate);
  const { factories } = useMyFactories();
  const [factoryChoice, setFactory] = useState("");
  const cameras = useResource<MonitoringCamera[]>(canSend ? `/api/monitoring/cameras${qs({ factoryId: factoryChoice })}` : null);
  const active = useMemo(() => (cameras.data ?? []).filter((c) => c.adminStatus === "Active"), [cameras.data]);
  const [cameraChoice, setCamera] = useState("");
  const camera = active.find((c) => c.id === cameraChoice) ?? active[0] ?? null;
  const [send, setSend] = useState(true);
  const [idleSeconds, setIdleSeconds] = useState(5);

  const [file, setFile] = useState<{ name: string; url: string } | null>(null);
  const [size, setSize] = useState<{ w: number; h: number } | null>(null);
  const [phase, setPhase] = useState<Phase>("idle");
  const [engine, setEngine] = useState<"GPU" | "CPU" | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [people, setPeople] = useState<Person[]>([]);
  const [signals, setSignals] = useState<Signal[]>([]);
  const [speed, setSpeed] = useState<{ ms: number; rate: number } | null>(null);
  const [frames, setFrames] = useState(0);
  const [sending, setSending] = useState<Sending>({ sent: 0, waiting: 0, error: null });

  const videoRef = useRef<HTMLVideoElement>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  const worker = useRef<Worker | null>(null);
  /** Increases with every start / stop: an older loop sees it changed and ends. */
  const run = useRef(0);

  // ?sample=… (the judge demo's link) has that sample ready to start.
  useEffect(() => {
    const id = new URLSearchParams(window.location.search).get("sample");
    const sample = SAMPLES.find((v) => v.id === id);
    if (sample) setFile({ name: sample.title, url: sampleUrl(sample.id) });
  }, []);
  useEffect(() => () => { run.current++; worker.current?.terminate(); worker.current = null; }, []);
  useEffect(() => () => { if (file?.url.startsWith("blob:")) URL.revokeObjectURL(file.url); }, [file]);

  function pick(f: File | undefined) {
    if (f) open({ name: f.name, url: URL.createObjectURL(f) });
  }

  function open(next: { name: string; url: string }) {
    stop();
    setProblem(null); setSize(null); setPeople([]); setSignals([]); setFrames(0); setSpeed(null); setPhase("idle");
    setSending({ sent: 0, waiting: 0, error: null });
    setFile(next);
  }

  const stop = useCallback(() => {
    run.current++;
    videoRef.current?.pause();
    setPhase((p) => (p === "running" || p === "loading" ? "done" : p));
  }, []);

  /** Asks the worker one thing and waits for its answer (one at a time). */
  const ask = useCallback((m: ToWorker, transfer: Transferable[] = []) => new Promise<FromWorker>((resolve, reject) => {
    const w = worker.current;
    if (!w) return reject(new Error("The detector was closed."));
    w.onmessage = (e: MessageEvent<FromWorker>) => (e.data.type === "error" ? reject(new Error(e.data.message)) : resolve(e.data));
    w.onerror = (e) => reject(new Error(e.message || "The detector stopped."));
    w.postMessage(m, transfer);
  }), []);

  async function start() {
    const video = videoRef.current;
    if (!video || !file || !size) return;
    const me = ++run.current;
    setProblem(null); setPeople([]); setSignals([]); setFrames(0); setSpeed(null);
    setSending({ sent: 0, waiting: 0, error: null });
    const runId = crypto.randomUUID();
    const target = send && canSend && camera ? { factoryId: camera.factoryId, cameraId: camera.id } : null;
    const queue: Signal[] = [];
    const finished = { value: false };
    try {
      if (!worker.current || !engine) {
        setPhase("loading");
        worker.current?.terminate();
        worker.current = new Worker(new URL("../../lib/floorVision/pose.worker.ts", import.meta.url), { type: "module" });
        const ready = await ask({ type: "load", origin: window.location.origin });
        if (ready.type === "ready") setEngine(ready.engine);
      }
      if (run.current !== me) return;
      setPhase("running");
      if (target) void deliver(target, runId, queue, finished);

      const tracker = new FloorTracker(size.w / size.h, idleSeconds);
      const scale = Math.min(1, 960 / size.w, 544 / size.h);
      video.currentTime = 0;
      video.playbackRate = 0.25;   // until the first answers show how fast the model is
      await video.play();
      let last = -1, loop: number | null = null, count = 0;
      while (run.current === me) {
        const t = video.currentTime;
        if (t - last < STEP) {
          if (video.ended) break;
          await new Promise((r) => setTimeout(r, 15));
          continue;
        }
        const began = performance.now();
        const bitmap = await createImageBitmap(video, { resizeWidth: Math.round(size.w * scale), resizeHeight: Math.round(size.h * scale), resizeQuality: "medium" });
        const r = await ask({ type: "frame", bitmap, t, reset: last < 0 }, [bitmap]);
        if (run.current !== me || r.type !== "result") break;
        last = t;
        const raised = tracker.update(r.people, t);
        setPeople(tracker.people());
        setFrames(++count);
        if (raised.length) {
          setSignals((cur) => [...raised.slice().reverse(), ...cur].slice(0, MAX_SIGNALS));
          if (target) {
            const fit = raised.filter((s) => s.seq <= MAX_SIGNALS);
            queue.push(...fit);
            setSending((s) => ({ ...s, waiting: s.waiting + fit.length }));
          }
        }
        // Play just fast enough that the model sees every STEP of the video.
        const took = (performance.now() - began) / 1000;
        loop = loop === null ? took : loop * 0.7 + took * 0.3;
        const rate = Math.min(1, Math.max(0.1, Math.round((STEP / loop) * 20) / 20));
        if (Math.abs(rate - video.playbackRate) >= 0.05) video.playbackRate = rate;
        setSpeed({ ms: r.ms, rate });
        if (video.ended) break;
      }
      if (run.current === me) { video.pause(); setPhase("done"); }
    } catch (e) {
      if (run.current === me) {
        run.current++;
        video.pause();
        setProblem(`The video could not be analysed: ${errorMessage(e)}`);
        setPhase("done");
        // Start the next attempt with a fresh detector.
        worker.current?.terminate(); worker.current = null; setEngine(null);
      }
    } finally {
      finished.value = true;
    }
  }

  /** Sends the run's signals in order, a few at a time. A retry can't store one twice (the server knows run and number). */
  async function deliver(target: { factoryId: string; cameraId: string }, runId: string, queue: Signal[], finished: { value: boolean }) {
    let failures = 0;
    while (queue.length > 0 || !finished.value) {
      if (queue.length === 0) { await new Promise((r) => setTimeout(r, 200)); continue; }
      const batch = queue.slice(0, SEND_BATCH);
      try {
        await apiJson("/api/monitoring/simulator/video-signals", {
          method: "POST", timeoutMs: 60_000,
          body: {
            ...target, runId,
            signals: batch.map((s) => ({
              seq: s.seq, kind: s.kind, trackId: `v${runId.slice(0, 4)}-${s.personId}`, confidence: s.confidence, state: s.state, previousState: s.previousState, videoSeconds: s.at
            }))
          }
        });
        failures = 0;
        queue.splice(0, batch.length);
        setSending((s) => ({ sent: s.sent + batch.length, waiting: s.waiting - batch.length, error: null }));
      } catch (e) {
        const refused = isApiError(e) && e.status >= 400 && e.status < 500 && e.status !== 429;
        if (refused || ++failures >= 4) {
          setSending((s) => ({ ...s, error: errorMessage(e) }));
          return;
        }
        await new Promise((r) => setTimeout(r, 2000 * failures));
      }
    }
  }

  const busy = phase === "loading" || phase === "running";
  const now = people.filter((p) => p.visible);
  const count = (s: WorkState) => now.filter((p) => p.state === s).length;

  return (
    <div className="space-y-4" data-testid="video-test">
      <Panel testId="video-test-setup">
        <div className="flex flex-wrap items-center gap-x-5 gap-y-3">
          <input ref={inputRef} type="file" accept="video/*" className="sr-only" tabIndex={-1} aria-label="Video file" data-testid="video-test-file"
            onChange={(e) => { pick(e.target.files?.[0]); e.target.value = ""; }} />
          <Button variant={file ? "secondary" : "primary"} iconLeft={<Film size={14} />} onClick={() => inputRef.current?.click()} disabled={busy}>
            {file ? "Change video" : "Choose video"}
          </Button>
          {file && (busy
            ? <Button variant="danger" iconLeft={<CircleStop size={14} />} onClick={stop} data-testid="video-test-stop">Stop</Button>
            : <Button variant="primary" iconLeft={<Play size={14} />} onClick={() => void start()} disabled={!size} data-testid="video-test-start">{phase === "done" ? "Run again" : "Start detection"}</Button>)}
          <FilterSelect label="No movement after" value={String(idleSeconds)} onChange={(v) => { if (!busy) setIdleSeconds(Number(v)); }} testId="video-test-idle">
            {[3, 5, 10, 20].map((s) => <option key={s} value={s}>{s} seconds</option>)}
          </FilterSelect>
          {canSend && (
            <label className="inline-flex items-center gap-2 text-caption text-fg-secondary">
              <input type="checkbox" checked={send} disabled={busy} onChange={(e) => setSend(e.target.checked)} data-testid="video-test-send" />
              Send signals to the monitoring room
            </label>
          )}
          {canSend && send && (factories?.length ?? 0) > 1 && (
            <FilterSelect label="Factory" value={factoryChoice} onChange={(v) => { if (!busy) { setFactory(v); setCamera(""); } }}>
              <option value="">All my factories</option>
              {factories!.map((f) => <option key={f.id} value={f.id}>{f.code} · {f.name}</option>)}
            </FilterSelect>
          )}
          {canSend && send && active.length > 0 && (
            <FilterSelect label="As camera" value={camera?.id ?? ""} onChange={(v) => { if (!busy) setCamera(v); }} testId="video-test-camera">
              {active.map((c) => <option key={c.id} value={c.id}>{c.code} · {c.name}</option>)}
            </FilterSelect>
          )}
        </div>
        <p className="mt-3 text-caption text-fg-tertiary">
          {file ? `${file.name} · ` : ""}Your video stays on this computer; only the signals are sent, marked Simulated because a recording is not the live floor.
        </p>
        {canSend && send && cameras.data && active.length === 0 && (
          <Callout className="mt-3" tone="info">There is no active camera to attach the signals to, so they will only show on this page.</Callout>
        )}
      </Panel>

      <Panel title="Want to test this model? Try one of these videos" subtitle="Choose a video, then press Start detection. Each person gets a box that shows what they are doing." icon={<Film size={15} />} testId="video-test-samples">
        <ul className="grid gap-3 sm:grid-cols-3">
          {SAMPLES.map((v) => {
            const url = sampleUrl(v.id), chosen = file?.url === url;
            return (
              <li key={v.id}>
                <button type="button" disabled={busy} aria-pressed={chosen} onClick={() => { if (!chosen) open({ name: v.title, url }); }} data-testid={`video-test-sample-${v.id}`}
                  className={`flex h-full w-full items-start gap-3 rounded-[var(--radius-control)] border p-2.5 text-left transition-colors disabled:cursor-not-allowed disabled:opacity-60 ${chosen ? "border-[var(--accent)]" : "border-border-subtle hover:border-border-strong"}`}>
                  {/* eslint-disable-next-line @next/next/no-img-element -- a small static poster */}
                  <img src={`/samples/${v.id}.jpg`} alt="" width={112} height={63} loading="lazy" className="w-28 shrink-0 rounded-sm" />
                  <span className="min-w-0 text-caption">
                    <span className="block font-medium text-fg-primary">{v.title}</span>
                    <span className="mt-0.5 block text-fg-secondary">{v.look}</span>
                    <span className="mt-0.5 block text-fg-tertiary">{chosen ? "Selected" : `${v.seconds} seconds`}</span>
                  </span>
                </button>
              </li>
            );
          })}
        </ul>
      </Panel>

      {problem && <Callout tone="danger" title="Video test" testId="video-test-problem">{problem}</Callout>}

      <div className="grid gap-4 xl:grid-cols-5">
        <div className="min-w-0 space-y-4 xl:col-span-3">
          <div className="relative w-full overflow-hidden rounded-[var(--radius-control)] bg-[#0b0f14]" style={{ aspectRatio: size ? `${size.w} / ${size.h}` : "16 / 9" }}>
            {file && (
              <video key={file.url} ref={videoRef} src={file.url} muted playsInline preload="auto" className="absolute inset-0 h-full w-full" data-testid="video-test-video"
                onLoadedMetadata={(e) => {
                  const v = e.currentTarget;
                  if (v.videoWidth && v.videoHeight) setSize({ w: v.videoWidth, h: v.videoHeight });
                  else setProblem("This file has no picture this browser can show. Use an MP4 (H.264) or WebM video.");
                }}
                onError={() => setProblem("This browser can't play this video. Use an MP4 (H.264) or WebM file.")} />
            )}
            {!file && (
              <button type="button" onClick={() => inputRef.current?.click()} className="absolute inset-0 grid place-items-center text-caption text-white/70 hover:text-white">
                <span className="inline-flex items-center gap-2"><Film size={16} aria-hidden /> Choose a video of the sewing floor</span>
              </button>
            )}
            {people.map((p) => <PersonBox key={p.id} p={p} />)}
            {phase === "loading" && <div className="absolute inset-0 grid place-items-center bg-black/60 text-caption text-white" role="status">Loading the detector (first time takes longer)…</div>}
            {engine && speed && (
              <span className="absolute bottom-2 left-2 rounded bg-black/70 px-1.5 py-0.5 text-[10px] text-white">
                {engine} · {speed.ms} ms per picture · playing at {speed.rate.toFixed(2)}×
              </span>
            )}
          </div>

          <div className="grid grid-cols-2 border border-border-subtle bg-surface-1 sm:grid-cols-4" data-testid="video-test-counts">
            <Count label="People in view" value={now.length} testId="count-people" />
            <Count label="Working" value={count("WORKING")} color={STATE.WORKING.color} testId="count-working" />
            <Count label="No work movement" value={count("NO_WORK_MOVEMENT")} color={STATE.NO_WORK_MOVEMENT.color} testId="count-still" />
            <Count label="Walking / can't tell" value={count("WALKING") + count("UNCLEAR")} testId="count-other" />
          </div>
        </div>

        <div className="min-w-0 space-y-4 xl:col-span-2">
          <Panel title="Signals" subtitle="Newest first · time in the video" icon={<Activity size={15} />} flush testId="video-test-signals"
            right={sending.sent + sending.waiting > 0 && (
              <Badge tone={sending.error ? "danger" : sending.waiting ? "info" : "success"} testId="video-test-sent">
                <Send size={11} aria-hidden /> {sending.sent} sent{sending.waiting ? ` · ${sending.waiting} ${sending.error ? "not sent" : "waiting"}` : ""}
              </Badge>
            )}>
            {sending.error && <Callout className="m-3" tone="warning" title="Signals were not all sent">{sending.error}</Callout>}
            {signals.length === 0 ? <p className="px-4 py-8 text-center text-caption text-fg-tertiary">No signals yet.</p> : (
              <ul className="max-h-[22rem] divide-y divide-border-subtle overflow-y-auto">
                {signals.map((s) => (
                  <li key={s.seq} className="flex items-center gap-2.5 px-4 py-2 text-caption">
                    <span className="h-2 w-2 shrink-0 rounded-full" style={{ background: s.state ? STATE[s.state].color : "var(--fg-tertiary)" }} aria-hidden />
                    <span className={s.state === "NO_WORK_MOVEMENT" ? "font-medium text-fg-primary" : "text-fg-secondary"}>{signalText(s)}</span>
                    <span className="ml-auto tabular-nums text-fg-tertiary">{s.at.toFixed(1)} s</span>
                  </li>
                ))}
              </ul>
            )}
            {sending.sent > 0 && (
              <p className="border-t border-border-subtle px-4 py-2.5 text-caption">
                <Link href={`${MON}${qs({ factory: camera?.factoryId, camera: camera?.id })}`} className="text-[var(--accent)]">See them in the monitoring room</Link>
              </p>
            )}
          </Panel>
        </div>
      </div>

      <Panel title="People" subtitle="Numbers belong to this video only; they don't identify anyone" icon={<Users size={15} />} flush testId="video-test-people">
        {people.length === 0 ? (
          <p className="px-4 py-8 text-center text-caption text-fg-tertiary">{phase === "done" && frames > 0 ? "Nobody in view." : "Start detection to follow the people in the video."}</p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-caption">
              <thead className="text-fg-tertiary">
                <tr className="border-b border-border-subtle">
                  <th className="px-4 py-2 font-normal">Person</th><th className="px-4 py-2 font-normal">Now</th><th className="px-4 py-2 font-normal">Why</th>
                  <th className="px-4 py-2 text-right font-normal">Working</th><th className="px-4 py-2 text-right font-normal">No movement</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border-subtle">
                {people.map((p) => (
                  <tr key={p.id} data-testid="video-test-person" data-state={p.state}>
                    <td className="px-4 py-2 text-fg-primary">Person {p.id}</td>
                    <td className="px-4 py-2"><Badge tone={STATE[p.state].tone} dot>{STATE[p.state].label}</Badge></td>
                    <td className="px-4 py-2 text-fg-secondary">{p.visible ? WHY[p.why] : "Hidden for a moment"}{p.state === "NO_WORK_MOVEMENT" ? ` for ${Math.round(p.stillFor)} s` : ""}</td>
                    <td className="px-4 py-2 text-right tabular-nums">{p.seconds.WORKING.toFixed(1)} s</td>
                    <td className="px-4 py-2 text-right tabular-nums">{p.seconds.NO_WORK_MOVEMENT.toFixed(1)} s</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Panel>

      <Callout tone="info" title="What this can and can't tell">
        <ScanLine size={12} className="mr-1 inline" aria-hidden />
        It judges hand movement and posture, so it can be wrong: someone sewing very still, or waiting for material, may show as no work movement. Check in person before acting, and never use it for pay or discipline.
      </Callout>
    </div>
  );
}

function PersonBox({ p }: { p: Person }) {
  const s = STATE[p.state];
  return (
    <div className="pointer-events-none absolute rounded-sm border-2" data-testid="video-test-box"
      style={{ left: `${p.box.x * 100}%`, top: `${p.box.y * 100}%`, width: `${p.box.w * 100}%`, height: `${p.box.h * 100}%`, borderColor: s.color, opacity: p.visible ? 1 : 0.35 }}>
      <span className="absolute left-0 top-0 whitespace-nowrap px-1 text-[10px] font-medium leading-4 text-black" style={{ background: s.color }}>
        {p.id}{p.state === "UNCLEAR" ? "" : ` · ${s.label}`}
      </span>
    </div>
  );
}

function Count({ label, value, color, testId }: { label: string; value: number; color?: string; testId: string }) {
  return (
    <div className="border-border-subtle p-4 [&:not(:last-child)]:border-r">
      <p className="flex items-center gap-1.5 text-caption text-fg-tertiary">{color && <span className="h-2 w-2 rounded-full" style={{ background: color }} aria-hidden />}{label}</p>
      <p className="text-[24px] font-light tabular-nums leading-tight text-fg-primary" data-testid={testId}>{value}</p>
    </div>
  );
}
