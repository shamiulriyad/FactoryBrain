"use client";

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { apiJson, errorMessage } from "@/lib/api";

/**
 * "Load older" for a newest-first list whose endpoint takes `before=<id of the last row>`.
 * `first` is the first page as the page already loads (and refreshes) it; older pages are
 * kept until `path` changes, i.e. until a filter changes.
 */
export function useOlder<T extends { id: string | number }>(path: string, first: T[] | null | undefined, pageSize: number, pick?: (body: unknown) => T[]) {
  const [state, setState] = useState<{ path: string; items: T[]; done: boolean }>({ path, items: [], done: false });
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const current = useRef(path);
  current.current = path;
  useEffect(() => { setError(null); setLoading(false); }, [path]);

  const mine = state.path === path;
  const items = useMemo(() => {
    const top = first ?? [];
    if (!mine || state.items.length === 0) return top;
    const seen = new Set(top.map((x) => x.id));
    return [...top, ...state.items.filter((x) => !seen.has(x.id))];
  }, [first, mine, state.items]);
  const hasMore = mine && state.items.length > 0 ? !state.done : (first?.length ?? 0) >= pageSize;

  const loadOlder = useCallback(async () => {
    const last = items[items.length - 1];
    if (!last || loading) return;
    setLoading(true);
    setError(null);
    try {
      const body = await apiJson<unknown>(`${path}${path.includes("?") ? "&" : "?"}before=${encodeURIComponent(String(last.id))}`);
      if (current.current !== path) return;
      const older = pick ? pick(body) : (body as T[]);
      // Keep the first page too: rows pushed off it by newer ones stay in the list.
      setState({ path, items: [...items, ...older], done: older.length < pageSize });
    } catch (e) {
      if (current.current === path) setError(errorMessage(e));
    } finally {
      if (current.current === path) setLoading(false);
    }
  }, [items, loading, path, pageSize, pick]);

  /** Forget a row that was deleted. */
  const remove = useCallback((id: T["id"]) => setState((s) => ({ ...s, items: s.items.filter((x) => x.id !== id) })), []);

  return { items, hasMore, loading, error, loadOlder, remove };
}
