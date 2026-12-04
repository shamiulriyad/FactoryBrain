"use client";

// Live medical emergencies over SignalR (/hubs/medical). Only emergency
// responders may connect (the server refuses negotiate otherwise) and the
// server puts each connection in its factories' groups from the token, so
// there is nothing to subscribe to. A "medicalEmergency" message carries a
// reference, status, type and location, never clinical text: the page
// reloads through the API. When the socket is down, pages keep polling and
// the stored notification still reaches the team.

import { useEffect, useRef, useState } from "react";
import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from "@microsoft/signalr";
import { getAccessToken } from "@/lib/auth";
import type { MedEmergencyPing } from "@/lib/medical";

export type MedLiveState = "connecting" | "live" | "reconnecting" | "offline" | "denied" | "off";

const RETRY_DELAYS = [0, 2_000, 5_000, 10_000, 20_000, 30_000];
const RESTART_AFTER_MS = 15_000;

export function useMedicalHub(onPing: (p: MedEmergencyPing) => void, enabled = true) {
  const [state, setState] = useState<MedLiveState>(enabled ? "connecting" : "off");
  const [last, setLast] = useState<MedEmergencyPing | null>(null);
  const ref = useRef(onPing);
  ref.current = onPing;

  useEffect(() => {
    if (!enabled) {
      setState("off");
      return;
    }
    let disposed = false;
    let timer: ReturnType<typeof setTimeout> | null = null;
    let conn: HubConnection | null = null;

    function build() {
      const c = new HubConnectionBuilder()
        .withUrl("/hubs/medical", { accessTokenFactory: getAccessToken })
        .withAutomaticReconnect(RETRY_DELAYS)
        .configureLogging(LogLevel.None)
        .build();
      c.on("medicalEmergency", (p: MedEmergencyPing) => {
        setLast(p);
        ref.current(p);
      });
      c.onreconnecting(() => !disposed && setState("reconnecting"));
      c.onreconnected(() => !disposed && setState("live"));
      c.onclose(() => {
        if (disposed) return;
        setState("offline");
        timer = setTimeout(start, RESTART_AFTER_MS);
      });
      return c;
    }

    async function start() {
      if (disposed) return;
      setState((s) => (s === "live" ? "reconnecting" : "connecting"));
      conn = build();
      try {
        await conn.start();
        if (disposed) {
          await conn.stop();
          return;
        }
        setState("live");
      } catch (e) {
        if (disposed) return;
        const message = e instanceof Error ? e.message : String(e);
        await conn?.stop().catch(() => undefined);
        if (/\b40[13]\b|Unauthorized|Forbidden/i.test(message)) {
          setState("denied");
          return;
        }
        setState("offline");
        timer = setTimeout(start, RESTART_AFTER_MS);
      }
    }

    void start();
    return () => {
      disposed = true;
      if (timer) clearTimeout(timer);
      if (conn && conn.state !== HubConnectionState.Disconnected) void conn.stop().catch(() => undefined);
    };
  }, [enabled]);

  return { state, last };
}
