"use client";

// Live QC camera for /app/vision. A camera at the inspection table (USB
// webcam, or the phone / tablet's own camera) watches the table; the page
// takes the picture itself, so nobody has to photograph each garment:
//   • Auto   — when a new garment is placed and held still, one picture is
//              taken (moving hands and the same garment again are ignored);
//   • Timer  — one picture every N seconds;
//   • Manual — only when "Check now" is pressed.
// Nobody types the product type: left empty, the vision model identifies the
// garment (T-shirt, trousers, jeans, …) and that becomes its product type.
// Each picture is a normal QC inspection (POST /api/qc/inspections): stored,
// analysed by the configured vision model, reviewed by an inspector. The
// results appear here as soon as the analysis finishes.

import Link from "next/link";
import { useCallback, useEffect, useRef, useState } from "react";
import { Camera, CircleStop, Play, ScanLine, Square, Webcam } from "lucide-react";
import { Badge } from "@/components/ui/Badge";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Select } from "@/components/ui/Field";
import { useBrowserCamera } from "@/lib/useBrowserCamera";
import { errorMessage } from "@/lib/api";
import { announceDataChanged } from "@/lib/useResource";
import { AUTO_PRODUCT, SEVERITY_TONE, STATUS_LABEL, STATUS_TONE, productLabel } from "@/lib/qcInspection";
import { createInspection, fetchInspection, type NewInspection } from "@/services/qc.api";
import type { QcInspectionDetail } from "@/services/contracts";

type Mode = "auto" | "timer" | "manual";
type Watch = "off" | "waiting" | "moving" | "settling" | "sending";

/** The production context of the pictures, or null when the form has errors (the page shows them). */
export type ContextProvider = () => Omit<NewInspection, "image"> | null;

type Result = { at: string; thumb: string; inspection: QcInspectionDetail | null; error?: string };

const SAMPLE_MS = 250;          // how often the motion check looks at the camera
const SMALL_W = 64, SMALL_H = 48;
// Scenes are compared by the share of pixels that clearly changed (any colour
// channel by more than PIXEL_DIFF), so a garment of another colour, or one that
// covers only part of the picture, still counts; camera noise does not.
const PIXEL_DIFF = 32;
const MOVE_SHARE = 0.02;        // more than 2 % of pixels changed since the last look → movement
const STILL_SHARE = 0.006;      // below this the picture is still
const STILL_FOR_MS = 1500;      // still this long → take the picture
const SAME_SHARE = 0.03;        // under 3 % different from the last picture / empty table → same scene, skip
const MAX_WIDTH = 1280;
const JPEG_QUALITY = 0.88;
const TIMER_CHOICES = [10, 20, 30, 60];
const KEEP_RESULTS = 12;

const WATCH_LABEL: Record<Watch, string> = {
  off: "Not checking",
  waiting: "Waiting for the next garment",
  moving: "Garment moving…",
  settling: "Holding still — taking the picture…",
  sending: "Sending for analysis…"
};

/** A small copy of the current camera picture (RGBA), for comparing scenes. */
function grab(video: HTMLVideoElement, canvas: HTMLCanvasElement): Uint8ClampedArray | null {
  const ctx = canvas.getContext("2d", { willReadFrequently: true });
  if (!ctx || video.videoWidth === 0) return null;
  ctx.drawImage(video, 0, 0, SMALL_W, SMALL_H);
  return ctx.getImageData(0, 0, SMALL_W, SMALL_H).data;
}

/** Share (0–1) of pixels that clearly differ between two pictures; 1 when one is missing. */
function changed(a: Uint8ClampedArray | null, b: Uint8ClampedArray | null): number {
  if (!a || !b) return 1;
  let n = 0;
  for (let i = 0; i < a.length; i += 4) {
    if (Math.abs(a[i] - b[i]) > PIXEL_DIFF || Math.abs(a[i + 1] - b[i + 1]) > PIXEL_DIFF || Math.abs(a[i + 2] - b[i + 2]) > PIXEL_DIFF) n++;
  }
  return n / (a.length / 4);
}

async function snapshot(video: HTMLVideoElement): Promise<{ file: File; thumb: string }> {
  const scale = Math.min(1, MAX_WIDTH / video.videoWidth);
  const c = document.createElement("canvas");
  c.width = Math.round(video.videoWidth * scale);
  c.height = Math.round(video.videoHeight * scale);
  c.getContext("2d")!.drawImage(video, 0, 0, c.width, c.height);
  const blob = await new Promise<Blob>((ok, fail) => c.toBlob((b) => (b ? ok(b) : fail(new Error("The camera picture could not be encoded."))), "image/jpeg", JPEG_QUALITY));
  const stamp = new Date().toISOString().replace(/[:.]/g, "-");
  const t = document.createElement("canvas");
  t.width = 160;
  t.height = Math.round((160 * c.height) / c.width);
  t.getContext("2d")!.drawImage(c, 0, 0, t.width, t.height);
  return { file: new File([blob], `live-${stamp}.jpg`, { type: "image/jpeg" }), thumb: t.toDataURL("image/jpeg", 0.7) };
}

export function LiveQcCamera({ getContext, canSubmit, aiConfigured }: { getContext: ContextProvider; canSubmit: boolean; aiConfigured: boolean }) {
  const cam = useBrowserCamera();
  const videoRef = useRef<HTMLVideoElement>(null);
  const smallRef = useRef<HTMLCanvasElement>(null);
  const [mode, setMode] = useState<Mode>("auto");
  const [every, setEvery] = useState(30);
  const [running, setRunning] = useState(false);
  const [watch, setWatch] = useState<Watch>("off");
  const [results, setResults] = useState<Result[]>([]);
  const [counts, setCounts] = useState({ sent: 0, defects: 0, clean: 0, failed: 0 });
  const [problem, setProblem] = useState<string | null>(null);
  const [emptySet, setEmptySet] = useState(false);

  // Motion state lives in refs: it changes four times a second.
  const prev = useRef<Uint8ClampedArray | null>(null);
  const lastSent = useRef<Uint8ClampedArray | null>(null);
  const empty = useRef<Uint8ClampedArray | null>(null);
  const stillSince = useRef<number | null>(null);
  const armed = useRef(true);   // a new picture needs movement first (or the very first still scene)
  const busy = useRef(false);
  const ctxRef = useRef<Omit<NewInspection, "image"> | null>(null);

  useEffect(() => {
    if (videoRef.current) videoRef.current.srcObject = cam.stream;
  }, [cam.stream]);

  // Stop checking when the camera goes away.
  useEffect(() => {
    if (cam.status !== "live" && running) { setRunning(false); setWatch("off"); }
  }, [cam.status, running]);

  // Follow each sent inspection until the analysis is done.
  useEffect(() => {
    const open = results.filter((r) => r.inspection && (r.inspection.status === "pending" || r.inspection.status === "processing"));
    if (open.length === 0) return;
    const timer = setTimeout(async () => {
      const fresh = await Promise.all(open.map((r) => fetchInspection(r.inspection!.id).catch(() => r.inspection!)));
      setResults((cur) => cur.map((r) => {
        const f = r.inspection ? fresh.find((x) => x.id === r.inspection!.id) : undefined;
        return f ? { ...r, inspection: f } : r;
      }));
      for (const f of fresh) {
        const before = open.find((o) => o.inspection!.id === f.id)!.inspection!;
        if (before.status === f.status || (f.status !== "completed" && f.status !== "failed")) continue;
        const modelFindings = f.findings.filter((x) => x.source === "model").length;
        setCounts((c) => f.status === "failed" ? { ...c, failed: c.failed + 1 } : modelFindings > 0 ? { ...c, defects: c.defects + 1 } : { ...c, clean: c.clean + 1 });
      }
    }, 2500);
    return () => clearTimeout(timer);
  }, [results]);

  const send = useCallback(async (reason: string) => {
    const video = videoRef.current;
    const ctx = ctxRef.current;
    if (!video || !ctx || busy.current || video.videoWidth === 0) return;
    busy.current = true;
    setWatch("sending");
    lastSent.current = grab(video, smallRef.current!);
    let shot: { file: File; thumb: string } | null = null;
    try {
      shot = await snapshot(video);
      const { inspection } = await createInspection({ ...ctx, image: shot.file, notes: [ctx.notes, `Live camera (${reason})`].filter(Boolean).join(" · ") }, crypto.randomUUID());
      setResults((cur) => [{ at: new Date().toISOString(), thumb: shot!.thumb, inspection }, ...cur].slice(0, KEEP_RESULTS));
      setCounts((c) => ({ ...c, sent: c.sent + 1 }));
      setProblem(null);
      announceDataChanged();
    } catch (e) {
      const msg = errorMessage(e);
      setProblem(msg);
      if (shot) setResults((cur) => [{ at: new Date().toISOString(), thumb: shot!.thumb, inspection: null, error: msg }, ...cur].slice(0, KEEP_RESULTS));
    } finally {
      busy.current = false;
      setWatch((w) => (w === "sending" ? "waiting" : w));
    }
  }, []);

  // Auto mode: watch for "something moved, then held still" and take one picture.
  useEffect(() => {
    if (!running || mode !== "auto") return;
    const id = setInterval(() => {
      const video = videoRef.current, small = smallRef.current;
      if (!video || !small || busy.current) return;
      const cur = grab(video, small);
      if (!cur) return;
      const moved = changed(cur, prev.current);
      prev.current = cur;
      if (moved > MOVE_SHARE) {
        armed.current = true;
        stillSince.current = null;
        setWatch("moving");
        return;
      }
      if (moved > STILL_SHARE || !armed.current) {
        stillSince.current = null;
        if (!armed.current) setWatch("waiting");
        return;
      }
      stillSince.current ??= Date.now();
      setWatch("settling");
      if (Date.now() - stillSince.current < STILL_FOR_MS) return;
      armed.current = false;
      stillSince.current = null;
      // Same garment as last time, or the empty table: nothing new to check.
      if (changed(cur, lastSent.current) < SAME_SHARE || changed(cur, empty.current) < SAME_SHARE) { setWatch("waiting"); return; }
      void send("auto");
    }, SAMPLE_MS);
    return () => clearInterval(id);
  }, [running, mode, send]);

  // Timer mode.
  useEffect(() => {
    if (!running || mode !== "timer") return;
    setWatch("waiting");
    const id = setInterval(() => void send(`every ${every}s`), every * 1000);
    return () => clearInterval(id);
  }, [running, mode, every, send]);

  function start() {
    const ctx = getContext();
    if (!ctx) { setProblem("Check the production context below first (the fields marked in red)."); return; }
    ctxRef.current = ctx;
    prev.current = null;
    stillSince.current = null;
    armed.current = true;          // a garment already on the table is checked once it is still
    setProblem(null);
    setRunning(true);
    setWatch("waiting");
  }

  function stop() {
    setRunning(false);
    setWatch("off");
  }

  function checkNow() {
    const ctx = running ? ctxRef.current : getContext();
    if (!ctx) { setProblem("Check the production context below first (the fields marked in red)."); return; }
    ctxRef.current = ctx;
    void send("manual");
  }

  function markEmpty() {
    if (!videoRef.current || !smallRef.current) return;
    empty.current = grab(videoRef.current, smallRef.current);
    setEmptySet(!!empty.current);
  }

  const live = cam.status === "live";
  // What the AI identified this session, most frequent first (the garment category of each piece).
  const byGarment = Object.entries(
    results.reduce<Record<string, number>>((acc, r) => {
      const p = r.inspection?.productType;
      if (p && p.toLowerCase() !== AUTO_PRODUCT) acc[p] = (acc[p] ?? 0) + 1;
      return acc;
    }, {})
  ).sort((a, b) => b[1] - a[1]);

  return (
    <div className="space-y-4" data-testid="qc-live">
      <div className="grid grid-cols-1 md:grid-cols-[minmax(0,1fr)_260px] gap-4 items-start">
        <div className="relative surface-2 aspect-video overflow-hidden rounded-lg">
          <video ref={videoRef} autoPlay muted playsInline className={live ? "h-full w-full object-contain bg-black" : "hidden"} data-testid="qc-live-video" />
          {!live && (
            <div className="absolute inset-0 flex flex-col items-center justify-center gap-2 text-fg-tertiary">
              <Webcam size={28} aria-hidden />
              <p className="text-caption">{cam.status === "starting" ? "Opening the camera…" : "Camera is off"}</p>
            </div>
          )}
          {live && (
            <div className="absolute left-2 top-2 flex flex-wrap gap-1.5">
              <Badge tone={running ? "danger" : "neutral"} dot>{running ? "LIVE CHECKING" : "Camera on"}</Badge>
              {running && <Badge tone={watch === "sending" ? "info" : watch === "settling" ? "warning" : "neutral"} testId="qc-live-state">{WATCH_LABEL[watch]}</Badge>}
            </div>
          )}
          <canvas ref={smallRef} width={SMALL_W} height={SMALL_H} className="hidden" aria-hidden />
        </div>

        <div className="space-y-3 text-caption">
          <label className="block">
            <span className="text-fg-tertiary">Camera</span>
            <Select value={cam.deviceId ?? ""} onChange={(e) => { cam.setDeviceId(e.target.value || null); if (live) void cam.start(e.target.value || null); }} disabled={running} data-testid="qc-live-device">
              {cam.devices.length === 0 && <option value="">Default camera</option>}
              {cam.devices.map((d) => <option key={d.deviceId} value={d.deviceId}>{d.label}</option>)}
            </Select>
          </label>
          {live ? (
            <Button type="button" variant="secondary" size="sm" onClick={() => { stop(); cam.stop(); }} data-testid="qc-live-camera-off"><Square size={13} /> Turn camera off</Button>
          ) : (
            <Button type="button" variant="primary" size="sm" onClick={() => void cam.start()} disabled={cam.status === "starting"} data-testid="qc-live-camera-on"><Camera size={13} /> Turn camera on</Button>
          )}

          <label className="block">
            <span className="text-fg-tertiary">When to take a picture</span>
            <Select value={mode} onChange={(e) => setMode(e.target.value as Mode)} disabled={running} data-testid="qc-live-mode">
              <option value="auto">Automatically, when a new garment is placed</option>
              <option value="timer">On a timer</option>
              <option value="manual">Only when I press “Check now”</option>
            </Select>
          </label>
          {mode === "timer" && (
            <label className="block">
              <span className="text-fg-tertiary">Every</span>
              <Select value={String(every)} onChange={(e) => setEvery(Number(e.target.value))} disabled={running}>
                {TIMER_CHOICES.map((s) => <option key={s} value={s}>{s} seconds</option>)}
              </Select>
            </label>
          )}
          {mode === "auto" && (
            <div className="space-y-1">
              <Button type="button" variant="ghost" size="sm" onClick={markEmpty} disabled={!live} data-testid="qc-live-empty">This is the empty table</Button>
              <p className="text-fg-tertiary">{emptySet ? "Empty table saved — it will not be checked." : "Optional: press with nothing on the table, so the empty table is never sent."}</p>
            </div>
          )}

          <div className="flex flex-wrap gap-2 pt-1">
            {mode !== "manual" && (running ? (
              <Button type="button" variant="secondary" size="sm" onClick={stop} data-testid="qc-live-stop"><CircleStop size={13} /> Stop checking</Button>
            ) : (
              <Button type="button" variant="primary" size="sm" onClick={start} disabled={!live || !canSubmit} data-testid="qc-live-start"><Play size={13} /> Start live checking</Button>
            ))}
            <Button type="button" variant={mode === "manual" ? "primary" : "secondary"} size="sm" onClick={checkNow} disabled={!live || !canSubmit || watch === "sending"} data-testid="qc-live-now">
              <ScanLine size={13} /> Check now
            </Button>
          </div>
        </div>
      </div>

      {cam.error && <Callout tone="danger" title="Camera problem">{cam.error.message}</Callout>}
      {problem && <Callout tone="warning" testId="qc-live-problem">{problem}</Callout>}
      {!aiConfigured && <Callout tone="warning">AI analysis is not configured, so pictures are stored for manual inspection only.</Callout>}

      <div>
        <div className="flex flex-wrap items-center gap-2 mb-2">
          <p className="eyebrow">This session</p>
          <Badge tone="neutral">{counts.sent} checked</Badge>
          <Badge tone="success">{counts.clean} no defect</Badge>
          <Badge tone="danger">{counts.defects} with defects</Badge>
          {counts.failed > 0 && <Badge tone="warning">{counts.failed} failed</Badge>}
          <Link href="/app/qc" className="ml-auto text-caption text-accent hover:underline">All inspections →</Link>
        </div>
        {byGarment.length > 0 && (
          <div className="flex flex-wrap items-center gap-1.5 mb-2" data-testid="qc-live-by-garment">
            <span className="text-caption text-fg-tertiary">By garment:</span>
            {byGarment.map(([g, n]) => <Badge key={g} tone="info">{g} × {n}</Badge>)}
          </div>
        )}
        {results.length === 0 ? (
          <p className="text-caption text-fg-tertiary">No pictures yet. {live ? "Start live checking, or press Check now." : "Turn the camera on to begin."}</p>
        ) : (
          <ul className="space-y-2" data-testid="qc-live-results">
            {results.map((r) => {
              const ins = r.inspection;
              const findings = ins?.findings.filter((f) => f.source === "model") ?? [];
              const done = ins && (ins.status === "completed" || ins.status === "reviewed");
              return (
                <li key={r.at} className="surface-2 p-2.5 flex gap-3 items-start" data-testid="qc-live-result">
                  {/* eslint-disable-next-line @next/next/no-img-element -- local thumbnail of the picture just taken */}
                  <img src={r.thumb} alt="" className="w-24 rounded object-cover shrink-0" />
                  <div className="min-w-0 flex-1 text-caption space-y-1">
                    <div className="flex flex-wrap items-center gap-2">
                      {ins ? <Link className="font-medium text-accent hover:underline" href={`/app/qc/${ins.id}`}>{ins.reference}</Link> : <span className="font-medium text-fg-primary">Not sent</span>}
                      {ins && (
                        <Badge tone={ins.productType.toLowerCase() === AUTO_PRODUCT ? "neutral" : "info"} title="Garment, as identified by the AI (or typed)" testId="qc-live-garment">
                          {productLabel(ins.productType, ins.status)}
                        </Badge>
                      )}
                      {ins && <Badge tone={STATUS_TONE[ins.status]}>{STATUS_LABEL[ins.status]}</Badge>}
                      {done && (findings.length === 0
                        ? <Badge tone="success" dot>No defect found</Badge>
                        : <Badge tone="danger" dot>{findings.length} defect{findings.length === 1 ? "" : "s"}</Badge>)}
                      <span className="text-fg-tertiary">{new Date(r.at).toLocaleTimeString("en-GB")}</span>
                    </div>
                    {r.error && <p className="field-error">{r.error}</p>}
                    {ins?.status === "failed" && ins.analysis.failureMessage && <p className="text-fg-tertiary">{ins.analysis.failureMessage}</p>}
                    {findings.length > 0 && (
                      <ul className="flex flex-wrap gap-1.5">
                        {findings.map((f) => (
                          <li key={f.id}><Badge tone={SEVERITY_TONE[f.severity]}>{f.defectType || f.categoryName || f.rawLabel || "defect"}{f.confidence != null ? ` · ${Math.round(f.confidence * 100)}%` : ""}</Badge></li>
                        ))}
                      </ul>
                    )}
                  </div>
                </li>
              );
            })}
          </ul>
        )}
        <p className="mt-2 text-[11px] text-fg-tertiary">
          Each picture is one AI analysis and is stored like an uploaded photo. AI findings are advisory: an inspector reviews them on the inspection page.
        </p>
      </div>
    </div>
  );
}
