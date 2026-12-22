import type { Metadata, Viewport } from "next";
import type { ReactNode } from "react";
import { Footer } from "@/components/v2/Footer";
import { Header } from "@/components/v2/Header";
import { siteFontVariables, v2FontVariables } from "@/lib/fonts";
import { SITE } from "@/lib/site/config";

/**
 * Public corporate website. Kept apart from the signed-in application
 * (app/app) and the auth pages: its own header, footer, fonts and tokens.
 * Header and footer use the new black-and-lime design (components/v2);
 * the homepage is built in it end to end.
 */
export const metadata: Metadata = {
  metadataBase: new URL(SITE.url),
  title: { default: `${SITE.name}: ${SITE.category}`, template: `%s | ${SITE.name}` },
  description: SITE.description,
  applicationName: SITE.name,
  openGraph: { siteName: SITE.name, type: "website", locale: "en_US" },
  twitter: { card: "summary_large_image" },
};

export const viewport: Viewport = { themeColor: "#0C0C0C" };

export default function SiteLayout({ children }: { children: ReactNode }) {
  const orgJsonLd = {
    "@context": "https://schema.org",
    "@type": "Organization",
    name: SITE.name,
    url: SITE.url,
    logo: `${SITE.url}/v2/brand/bunonbrain-icon-512.png`,
    slogan: SITE.tagline,
    description: SITE.description,
    ...(SITE.social.length ? { sameAs: SITE.social.map((s) => s.href) } : {}),
  };
  return (
    <div id="top" className={`${siteFontVariables} ${v2FontVariables} site-root flex min-h-[100dvh] flex-col bg-[#0C0C0C]`}>
      <a
        href="#main"
        className="sr-only z-[60] rounded-lg bg-brand-navy px-4 py-2 text-white focus:not-sr-only focus:fixed focus:left-4 focus:top-4"
      >
        Skip to content
      </a>
      <div className="v2-root">
        <Header />
      </div>
      <main id="main" className="site-v2 flex-1">
        {children}
      </main>
      <div className="v2-root">
        <Footer />
      </div>
      <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: JSON.stringify(orgJsonLd) }} />
    </div>
  );
}
