import Link from "next/link";
import { FOOTER } from "@/content/site/navigation";
import { BrandLogo, BrandSymbol } from "./BrandMark";
import { WORDMARK_BRAIN, WORDMARK_BUNON } from "./wordmark-paths";

/** The site footer in the new design: every section of the site, then the large outlined wordmark. */
export function Footer() {
  return (
    <footer className="bg-[rgb(var(--v2-ink))] text-white">
      <div className="mx-auto max-w-[1440px] px-6 lg:px-10">
        <div className="grid gap-12 border-t border-white/10 py-14 lg:grid-cols-[minmax(0,0.9fr)_minmax(0,2.1fr)]">
          <div>
            <BrandLogo height={36} tone="onDark" />
            <p className="v2-mono mt-4 text-[0.6rem] text-white/50">Intelligence for the garment industry</p>
            <p className="mt-4 max-w-[22rem] text-[0.86rem] leading-relaxed text-white/50">
              The brain of a garment factory: it sees the floor, remembers every document, and tells the right person what to do.
            </p>
          </div>
          <div className="grid grid-cols-2 gap-10 sm:grid-cols-3 lg:grid-cols-5">
            {FOOTER.map((g) => (
              <nav key={g.title} aria-label={g.title}>
                <p className="v2-mono text-[0.6rem] text-white/40">{g.title}</p>
                <ul className="mt-4 space-y-2">
                  {g.links.map((l) => (
                    <li key={l.href}>
                      <Link href={l.href} className="text-[0.84rem] text-white/70 hover:text-[rgb(var(--v2-lime))]">
                        {l.label}
                      </Link>
                    </li>
                  ))}
                </ul>
              </nav>
            ))}
          </div>
        </div>
        <div className="v2-mono flex flex-wrap items-center justify-between gap-4 border-t border-white/10 py-5 text-[0.58rem] text-white/45">
          <p>© {new Date().getFullYear()} BunonBrain · Dhaka · GMT+6</p>
          <div className="flex flex-wrap items-center gap-5">
            <Link href="/legal/privacy-policy" className="hover:text-white">Privacy</Link>
            <Link href="/legal/terms-of-service" className="hover:text-white">Terms</Link>
            <Link href="/brand" className="hover:text-white">Brand</Link>
            <Link href="/login" className="hover:text-white">Sign in</Link>
            <a href="#top" className="v2-bg-lime px-2 py-1">Back to top</a>
          </div>
        </div>
        {/* The large outlined wordmark */}
        <div className="relative mb-6 mt-4 select-none" aria-hidden>
          <span className="v2-corner -left-[3px] -top-[3px]" />
          <span className="v2-corner -right-[3px] -top-[3px]" />
          <span className="v2-corner -bottom-[3px] -left-[3px]" />
          <span className="v2-corner -bottom-[3px] -right-[3px]" />
          <svg viewBox="51.2 10.4 160.2 27.2" className="h-auto w-full">
            <path d={WORDMARK_BUNON} className="v2-outline-text" vectorEffect="non-scaling-stroke" />
            <path d={WORDMARK_BRAIN} className="v2-outline-text" vectorEffect="non-scaling-stroke" />
          </svg>
        </div>
        <div className="flex justify-center pb-10">
          <BrandSymbol size={28} tone="onDark" />
        </div>
      </div>
    </footer>
  );
}
