"use client";

import { useLayoutEffect } from "react";
import { storedTheme } from "@/lib/theme";
import { syncTheme } from "@/lib/useTheme";

/**
 * Keeps <html> on the saved theme. The script in the root layout has already set
 * it; this covers the case where React draws the whole document again after an
 * error and puts back the server's class.
 */
export function ThemeSync() {
  useLayoutEffect(() => {
    if (!document.documentElement.classList.contains(storedTheme())) syncTheme();
  }, []);
  return null;
}
