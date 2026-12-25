"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { Smartphone } from "lucide-react";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { PasswordInput } from "@/components/ui/PasswordInput";
import { vibrationMmS, type MotionSample } from "@/lib/vibration";

const SEND_EVERY_MS = 3000;
const WINDOW_S = 3;
const STORE = "bb.phone-sensor";

type Sent = { ok: number; failed: number; last: string | null };
type MotionPermission = { requestPermission?: () => Promise<"granted" | "denied"> };

/** Reads the phone's accelerometer and posts vibration with a device key, exactly like any other HTTP device. */
export function PhoneSensor() {
  const [id, setId] = useState("");
  const [key, setKey] = useState("");
  const [on, setOn] = useState(false);
  const [value, setValue] = useState<number | null>(null);
  const [sent, setSent] = useState<Sent>({ ok: 0, failed: 0, last: null });
  const [error, setError] = useState<string | null>(null);
  const samples = useRef<MotionSample[]>([]);

  // The link from the device dialog carries id and key after '#', which browsers never send to a server.
  useEffect(() => {
    const h = new URLSearchParams(window.location.hash.slice(1));
    let saved: { id?: string; key?: string } = {};
    try { saved = JSON.parse(sessionStorage.getItem(STORE) ?? "{}"); } catch { /* storage off or unreadable: type them in */ }
    setId(h.get("id") ?? saved.id ?? "");
    setKey(h.get("key") ?? saved.key ?? "");
    if (window.location.hash) window.history.replaceState(null, "", window.location.pathname);
  }, []);

  const send = useCallback(async () => {
    const mm = vibrationMmS(samples.current);
    setValue(mm);
    if (mm === null) {
      setError("No motion readings yet. Open this page on a phone and keep it on the screen.");
      return;
    }
    try {
      const res = await fetch("/api/iot/device/telemetry", {
        method: "POST",
        credentials: "omit",
        cache: "no-store",
        headers: { "Content-Type": "application/json", "X-Device-Id": id.trim(), "X-Device-Key": key.trim() },
        body: JSON.stringify({
          messageId: `phone-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`,
          occurredAt: new Date().toISOString(),
          vibrationMmS: Math.min(10_000, Math.round(mm * 10) / 10)
        })
      });
      if (res.ok) {
        setError(null);
        setSent((s) => ({ ...s, ok: s.ok + 1, last: new Date().toLocaleTimeString() }));
        return;
      }
      const problem = (await res.json().catch(() => null)) as { detail?: string } | null;
      setSent((s) => ({ ...s, failed: s.failed + 1 }));
      setError(problem?.detail ?? `The server answered ${res.status}.`);
      if (res.status === 401 || res.status === 403) setOn(false);
    } catch {
      setSent((s) => ({ ...s, failed: s.failed + 1 }));
      setError("No connection to the server. Trying again.");
    }
  }, [id, key]);

  useEffect(() => {
    if (!on) return;
    samples.current = [];
    const onMotion = (e: DeviceMotionEvent) => {
      const a = e.acceleration?.x != null ? e.acceleration : e.accelerationIncludingGravity;
      if (a?.x == null || a.y == null || a.z == null) return;
      const t = e.timeStamp / 1000;
      const list = samples.current;
      list.push({ t, x: a.x, y: a.y, z: a.z });
      while (list.length && t - list[0].t > WINDOW_S) list.shift();
    };
    window.addEventListener("devicemotion", onMotion);
    let busy = false;
    const timer = window.setInterval(() => {
      if (busy || document.hidden) return;
      busy = true;
      void send().finally(() => { busy = false; });
    }, SEND_EVERY_MS);
    let lock: WakeLockSentinel | null = null;
    let ended = false;
    const keepAwake = () => {
      if (document.hidden) {
        samples.current = [];
        return;
      }
      navigator.wakeLock?.request("screen")
        .then((l) => { if (ended) void l.release(); else lock = l; })
        .catch(() => { /* the screen may dim; nothing else changes */ });
    };
    keepAwake();
    document.addEventListener("visibilitychange", keepAwake);
    return () => {
      ended = true;
      window.removeEventListener("devicemotion", onMotion);
      window.clearInterval(timer);
      document.removeEventListener("visibilitychange", keepAwake);
      void lock?.release();
    };
  }, [on, send]);

  async function start() {
    setError(null);
    if (typeof DeviceMotionEvent === "undefined") {
      setError("This browser has no motion sensor access. Use Chrome on Android or Safari on iPhone.");
      return;
    }
    const ask = (DeviceMotionEvent as unknown as MotionPermission).requestPermission;
    if (ask) {
      const answer = await ask.call(DeviceMotionEvent).catch(() => "denied" as const);
      if (answer !== "granted") {
        setError("Motion access was refused. Allow it in the browser's settings for this site and try again.");
        return;
      }
    }
    try { sessionStorage.setItem(STORE, JSON.stringify({ id: id.trim(), key: key.trim() })); } catch { /* only a convenience */ }
    setSent({ ok: 0, failed: 0, last: null });
    setValue(null);
    setOn(true);
  }

  return (
    <main className="mx-auto flex min-h-[100dvh] w-full max-w-md flex-col gap-5 p-5" data-testid="phone-sensor">
      <header>
        <h1 className="flex items-center gap-2 text-[22px] font-medium"><Smartphone size={20} aria-hidden />Phone sensor</h1>
        <p className="mt-1 text-caption text-fg-secondary">Place the phone on a machine. It sends the vibration it measures every {SEND_EVERY_MS / 1000} seconds.</p>
      </header>

      {on ? (
        <section className="rounded border border-border-subtle p-6 text-center">
          <p className="text-caption text-fg-secondary">Vibration</p>
          <p className="my-1 text-[56px] leading-none tabular-nums" data-testid="phone-sensor-value">{value === null ? "…" : value.toFixed(1)}</p>
          <p className="text-caption text-fg-secondary">mm/s</p>
          <p className="mt-4 text-caption text-fg-secondary" aria-live="polite">
            {sent.last ? `${sent.ok} readings received, last at ${sent.last}` : "Waiting for the first reading"}
            {sent.failed > 0 ? `, ${sent.failed} not received` : ""}
          </p>
        </section>
      ) : (
        <form className="grid gap-3" onSubmit={(e) => { e.preventDefault(); void start(); }}>
          <Field label="Device id">{(ids) => (
            <Input id={ids.id} value={id} onChange={(e) => setId(e.target.value)} autoCapitalize="none" autoCorrect="off" spellCheck={false} required />
          )}</Field>
          <Field label="Device key" hint="Issued in the device's IoT connection settings">{(ids) => (
            <PasswordInput id={ids.id} value={key} onChange={(e) => setKey(e.target.value)} autoComplete="off" required />
          )}</Field>
          <Button type="submit" variant="primary" disabled={!id.trim() || !key.trim()}>Start sending</Button>
        </form>
      )}
      {on && <Button onClick={() => setOn(false)}>Stop</Button>}
      {error && <Callout tone="danger">{error}</Callout>}
      <p className="text-caption text-fg-tertiary">Keep this page open and the screen on. A phone measures slow vibration only (up to about 30 Hz) and is not a calibrated instrument.</p>
    </main>
  );
}
