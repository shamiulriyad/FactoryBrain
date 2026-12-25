"use client";

import { Moon, Sun } from "lucide-react";
import { cn } from "@/lib/cn";
import { setTheme, useTheme } from "@/lib/useTheme";

/** Light or dark, on the public website. Signed in, the same switch is in the account menu. */
export function ThemeToggle({ className }: { className?: string }) {
  const theme = useTheme();
  const next = theme === "dark" ? "light" : "dark";
  const Icon = next === "light" ? Sun : Moon;
  return (
    <button type="button" onClick={() => setTheme(next)} className={cn("inline-flex items-center gap-1.5 transition-colors", className)} data-testid="site-theme">
      <Icon size={13} aria-hidden />
      {next === "light" ? "Light mode" : "Dark mode"}
    </button>
  );
}
