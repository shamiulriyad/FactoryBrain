import { Big_Shoulders, IBM_Plex_Mono, IBM_Plex_Sans, Inter_Tight, Outfit } from "next/font/google";

/**
 * BunonBrain typefaces, shared by the marketing homepage and the app
 * sidebar so each font file is downloaded once.
 *
 * Google Fonts merged "Big Shoulders Display" and "Big Shoulders Text" into
 * one family, "Big Shoulders", with an optical-size (opsz) axis. Loading that
 * axis lets the browser pick the condensed Display cut for large headlines
 * and the Text cut for small labels (font-optical-sizing: auto). The opsz
 * axis needs the variable weight range, so no `weight` list here.
 */
export const displayFont = Big_Shoulders({
  subsets: ["latin"],
  axes: ["opsz"],
  variable: "--font-display",
  // The homepage headline is the LCP element. "optional" paints it once: in
  // Big Shoulders if the font is already there (preloaded / cached),
  // otherwise in a condensed system fallback, with no late swap or shift.
  display: "optional",
  adjustFontFallback: false,
  fallback: ["Impact", "sans-serif-condensed", "Arial Narrow", "sans-serif"],
});

/**
 * The same face for the signed-in app, with a normal swap: the wordmark and
 * floor codes always end up in Big Shoulders (cached after the first visit),
 * instead of staying in a stand-in like the homepage's "optional" headline.
 */
export const displayFontApp = Big_Shoulders({
  subsets: ["latin"],
  axes: ["opsz"],
  variable: "--font-display",
  display: "swap",
  // Next has no fallback metrics for the merged "Big Shoulders" family yet.
  adjustFontFallback: false,
  fallback: ["Impact", "sans-serif-condensed", "Arial Narrow", "sans-serif"],
});

export const plexSans = IBM_Plex_Sans({
  subsets: ["latin"],
  weight: ["400", "500", "600"],
  variable: "--font-plex",
  display: "swap",
});

export const plexMono = IBM_Plex_Mono({
  subsets: ["latin"],
  weight: ["400", "500"],
  variable: "--font-plex-mono",
  display: "swap",
  // Labels only; never the LCP element.
  preload: false,
});

/**
 * Outfit: the geometric sans the BunonBrain wordmark is drawn from. The logo
 * itself is outlined (components/brand/logoPaths.ts); this font is only
 * loaded on the brand page, for the type specimen.
 */
export const wordmarkFont = Outfit({
  subsets: ["latin"],
  weight: ["400", "600", "700"],
  variable: "--font-wordmark",
  display: "swap",
  preload: false,
});

/**
 * Corporate website headings: Outfit, the geometric face behind the logo.
 * Loaded (and preloaded) only by the public site layout.
 */
export const siteHeadingFont = Outfit({
  subsets: ["latin"],
  weight: ["500", "600", "700"],
  variable: "--font-heading",
  display: "swap",
});

/** Public corporate site: headings, body and labels. */
export const siteFontVariables = `${siteHeadingFont.variable} ${plexSans.variable} ${plexMono.variable}`;

/** Class names that define the three CSS font variables (marketing pages). */
export const fontVariables = `${displayFont.variable} ${plexSans.variable} ${plexMono.variable}`;

/** Same, for the signed-in app. */
export const appFontVariables = `${displayFontApp.variable} ${plexSans.variable} ${plexMono.variable}`;

/**
 * The /v2 homepage: a light, tight grotesk for its large thin headlines,
 * with IBM Plex Mono for the small labels.
 */
export const v2Font = Inter_Tight({
  subsets: ["latin"],
  weight: ["300", "400", "500"],
  variable: "--font-v2",
  display: "swap",
});

export const v2FontVariables = `${v2Font.variable} ${plexMono.variable}`;
