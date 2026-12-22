import type { Metadata, Viewport } from "next";
import type { ReactNode } from "react";
import { v2FontVariables } from "@/lib/fonts";

/**
 * The new homepage design, kept apart from the current site: its own header,
 * footer, fonts and colours (.v2-* in globals.css). Not indexed until it
 * replaces the homepage at "/".
 */
export const metadata: Metadata = {
  title: "BunonBrain · The brain of a garment factory",
  description:
    "BunonBrain turns a garment factory's cameras, machines, records and documents into decisions, and brings each one to the person who can act on it. Built for Bangladesh's RMG factories.",
  robots: { index: false, follow: true },
};

export const viewport: Viewport = { themeColor: "#0C0C0C", colorScheme: "dark" };

/** Skip the intro on later visits in the same session, before first paint. */
const introBootstrap = `try{if(sessionStorage.getItem('v2-intro'))document.documentElement.classList.add('v2-seen')}catch(e){}`;

export default function V2Layout({ children }: { children: ReactNode }) {
  return (
    <div id="top" className={`${v2FontVariables} v2-root min-h-[100dvh]`}>
      <script dangerouslySetInnerHTML={{ __html: introBootstrap }} />
      {children}
    </div>
  );
}
