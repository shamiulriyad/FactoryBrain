"use client";

// One fetch-state shape for every API-backed panel: first load, background
// refresh, error (kept next to the last good data), manual reload and
// optional polling that pauses while the tab is hidden.
//
// The last answer for each address is kept in memory for the signed-in person,
// so a page opened again shows its last numbers at once while a fresh request
// runs in the background. The memory is dropped when the person changes or signs
// out, and never written to disk.

import { useCallback, useEffect, useRef, useState } from "react";
import { apiJson, isAbort } from "@/lib/api";
import { useAuthStore } from "@/lib/auth";

const CACHE_MAX = 80;
const CACHE_TTL_MS = 15 * 60_000;
const cache = new Map<string, { data: unknown; at: number }>();
let cacheOwner: string | null = null;

function owner(): string | null {
  const id = useAuthStore.getState().user?.id ?? null;
  if (id !== cacheOwner) {
    cache.clear();
    cacheOwner = id;
  }
  return id;
}

function readCache<T>(path: string): { data: T; at: number } | null {
  if (!owner()) return null;
  const hit = cache.get(path);
  if (!hit) return null;
  if (Date.now() - hit.at > CACHE_TTL_MS) {
    cache.delete(path);
    return null;
  }
  return hit as { data: T; at: number };
}

function writeCache(path: string, data: unknown) {
  if (!owner()) return;
  cache.delete(path);
  cache.set(path, { data, at: Date.now() });
  if (cache.size > CACHE_MAX) cache.delete(cache.keys().next().value as string);
}

// Two panels on one page asking for the same address share one request.
const pending = new Map<string, Promise<unknown>>();

// A reload after a change (fresh = true) always starts a new request, so it never
// gets an answer that was started before the change.
function fetchShared<T>(path: string, fresh: boolean): Promise<T> {
  let p = fresh ? undefined : (pending.get(path) as Promise<T> | undefined);
  if (!p) {
    const mine: Promise<T> = apiJson<T>(path).finally(() => { if (pending.get(path) === mine) pending.delete(path); });
    p = mine;
    pending.set(path, p);
  }
  return p;
}

if (typeof window !== "undefined") {
  // Sign-out, an ended session or a demo role switch: forget everything at once.
  useAuthStore.subscribe((s, prev) => {
    if (s.user?.id !== prev.user?.id) owner();
  });
}

export type Resource<T> = {
  data: T | null;
  error: Error | null;
  /** True until the first response (success or failure). */
  loading: boolean;
  /** True while any request is in flight (first load or refresh). */
  refreshing: boolean;
  /** When the last successful response arrived. */
  updatedAt: Date | null;
  reload: () => Promise<void>;
  /** Replace the cached data after a mutation returned the new state. */
  setData: (next: T | ((cur: T | null) => T | null)) => void;
};

export function useResource<T>(path: string | null, opts: { pollMs?: number } = {}): Resource<T> {
  const { pollMs } = opts;
  const [first] = useState(() => (path ? readCache<T>(path) : null));
  const [data, setDataState] = useState<T | null>(first ? first.data : null);
  const [error, setError] = useState<Error | null>(null);
  const [loading, setLoading] = useState(path !== null && !first);
  const [refreshing, setRefreshing] = useState(false);
  const [updatedAt, setUpdatedAt] = useState<Date | null>(first ? new Date(first.at) : null);
  const inflight = useRef<AbortController | null>(null);

  const load = useCallback(async (fresh: boolean) => {
    if (!path) return;
    inflight.current?.abort();
    const ctrl = new AbortController();
    inflight.current = ctrl;
    setRefreshing(true);
    try {
      const body = await fetchShared<T>(path, fresh);
      // A newer request or unmount replaced this one: drop the answer.
      if (ctrl.signal.aborted) return;
      writeCache(path, body);
      setDataState(body);
      setError(null);
      setUpdatedAt(new Date());
    } catch (e) {
      if (isAbort(e) || ctrl.signal.aborted) return;
      setError(e as Error);
    } finally {
      if (inflight.current === ctrl) {
        inflight.current = null;
        setRefreshing(false);
        setLoading(false);
      }
    }
  }, [path]);
  const reload = useCallback(() => load(true), [load]);

  useEffect(() => {
    const hit = path ? readCache<T>(path) : null;
    if (hit) {
      setDataState(hit.data);
      setUpdatedAt(new Date(hit.at));
    }
    setLoading(path !== null && !hit);
    void load(false);
    return () => inflight.current?.abort();
  }, [load, path]);

  useEffect(() => {
    if (!pollMs || !path) return;
    const id = setInterval(() => {
      if (typeof document !== "undefined" && document.visibilityState === "hidden") return;
      void load(false);
    }, pollMs);
    return () => clearInterval(id);
  }, [pollMs, path, load]);

  const setData = useCallback((next: T | ((cur: T | null) => T | null)) => {
    setDataState((cur) => {
      const value = typeof next === "function" ? (next as (c: T | null) => T | null)(cur) : next;
      if (path && value !== null) writeCache(path, value);
      return value;
    });
  }, [path]);

  return { data, error, loading, refreshing, updatedAt, reload, setData };
}

/** Fire a window event that API-backed views listen to after a mutation elsewhere. */
export const DATA_CHANGED_EVENT = "bunonbrain:insights-refresh";

export function announceDataChanged() {
  if (typeof window !== "undefined") window.dispatchEvent(new CustomEvent(DATA_CHANGED_EVENT));
}

/** Re-run `fn` whenever another view announces a change. */
export function useOnDataChanged(fn: () => void) {
  const ref = useRef(fn);
  ref.current = fn;
  useEffect(() => {
    const handler = () => ref.current();
    window.addEventListener(DATA_CHANGED_EVENT, handler);
    return () => window.removeEventListener(DATA_CHANGED_EVENT, handler);
  }, []);
}
