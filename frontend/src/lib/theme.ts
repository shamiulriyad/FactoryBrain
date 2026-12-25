/**
 * Light and dark mode. The colours live in globals.css as tokens under
 * `html.dark` (ink and lime, the default) and `html.light`; this file only
 * decides which of the two classes <html> carries.
 */
export type Theme = "dark" | "light";

/**
 * Where the choice is kept. Not "bunonbrain:theme": older builds wrote that key
 * for a different light theme, and those people should stay on dark until they
 * choose light here.
 */
export const THEME_KEY = "bunonbrain:color-mode";
export const DEFAULT_THEME: Theme = "dark";

/** The browser's address-bar colour: the page background of each theme. */
const PAGE_COLOR: Record<Theme, string> = { dark: "#0C0C0C", light: "#FFFFFF" };

/** Runs in <head>, before anything is painted, so a saved light theme never flashes dark. */
export const themeBootstrap = `try{if(JSON.parse(localStorage.getItem("${THEME_KEY}"))==="light"){var d=document,c=d.documentElement.classList;c.remove("dark");c.add("light");var m=d.querySelector('meta[name="theme-color"]');m&&m.setAttribute("content","${PAGE_COLOR.light}")}}catch(e){}`;

/** The saved choice, or dark. */
export function storedTheme(): Theme {
  try {
    return JSON.parse(window.localStorage.getItem(THEME_KEY) ?? "null") === "light" ? "light" : DEFAULT_THEME;
  } catch {
    return DEFAULT_THEME;
  }
}

/** The theme on screen now. */
export function currentTheme(): Theme {
  return document.documentElement.classList.contains("light") ? "light" : "dark";
}

export function applyTheme(theme: Theme) {
  const root = document.documentElement;
  if (currentTheme() !== theme) {
    // Everything changes in one step instead of each element fading at its own speed.
    root.classList.add("theme-switching");
    window.setTimeout(() => root.classList.remove("theme-switching"), 60);
  }
  root.classList.toggle("light", theme === "light");
  root.classList.toggle("dark", theme === "dark");
  for (const m of document.querySelectorAll('meta[name="theme-color"]')) m.setAttribute("content", PAGE_COLOR[theme]);
}
