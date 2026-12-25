import type { Metadata } from "next";
import "./globals.css";
import { v2FontVariables } from "@/lib/fonts";
import { themeBootstrap } from "@/lib/theme";
import { ThemeSync } from "@/components/ThemeSync";

export const metadata: Metadata = {
  title: "BunonBrain — Factory Brain for mid-tier BD RMG plants",
  description:
    "BunonBrain is the operations layer for a mid-tier Bangladeshi garment plant. Factory Brain assembles the agents that run the floor.",
  applicationName: "BunonBrain",
  // Favicon and Apple touch icon come from app/icon.svg and app/apple-icon.png
  // (the BunonBrain app-icon tile); the PWA icons are listed in app/manifest.ts.
};


export default function RootLayout({ children }: { children: React.ReactNode }) {
  // Dark is the default; the script swaps in a saved light theme before the first paint.
  return (
    <html lang="en" className="dark" suppressHydrationWarning>
      <head>
        <meta name="theme-color" content="#0C0C0C" />
        <script dangerouslySetInnerHTML={{ __html: themeBootstrap }} />
      </head>
      <body className={v2FontVariables}>
        <ThemeSync />
        {children}
      </body>
    </html>
  );
}
