"use client";

import { useSyncExternalStore } from "react";
import { persist } from "@/lib/persist";
import { DEFAULT_THEME, THEME_KEY, applyTheme, currentTheme, storedTheme, type Theme } from "@/lib/theme";

const listeners = new Set<() => void>();

function show(theme: Theme) {
  applyTheme(theme);
  listeners.forEach((l) => l());
}

/** Switches the theme now and remembers it in this browser. */
export function setTheme(theme: Theme) {
  persist.set(THEME_KEY, theme);
  show(theme);
}

/** Puts <html> back in step with what is saved (after the saved settings were cleared). */
export function syncTheme() {
  show(storedTheme());
}

/** Another tab changed the theme (or cleared this site's storage): follow it. */
function onStorage(e: StorageEvent) {
  if (e.key === THEME_KEY || e.key === null) syncTheme();
}

function subscribe(listener: () => void) {
  if (listeners.size === 0) window.addEventListener("storage", onStorage);
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
    if (listeners.size === 0) window.removeEventListener("storage", onStorage);
  };
}

/** The theme on screen; re-renders when it changes. */
export function useTheme(): Theme {
  return useSyncExternalStore(subscribe, currentTheme, () => DEFAULT_THEME);
}
