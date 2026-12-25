import Link from "next/link";
import { BrandLogo } from "@/components/v2/BrandMark";
import { v2FontVariables } from "@/lib/fonts";

export const metadata = { title: "Page not found | BunonBrain", robots: { index: false } };

const LINKS = [
  ["Home", "/"],
  ["Product", "/product"],
  ["Solutions", "/solutions"],
  ["Resources", "/resources"],
  ["Help center", "/help"],
  ["Contact", "/contact"],
];

/** 404 for every route (public site and application), in the ink and lime design. */
export default function NotFound() {
  return (
    <div className={`${v2FontVariables} flex min-h-[100dvh] flex-col bg-site-bg font-[family-name:var(--font-v2)] text-fg-primary`}>
      <header className="mx-auto flex h-[72px] w-full max-w-[1200px] items-center px-4 sm:px-6 lg:px-8">
        <Link href="/" aria-label="BunonBrain home" className="inline-flex min-h-11 items-center">
          <BrandLogo height={32} tone="auto" />
        </Link>
      </header>
      <main id="main" className="mx-auto flex w-full max-w-[1200px] flex-1 flex-col justify-center px-4 py-16 sm:px-6 lg:px-8">
        <p className="inline-flex items-center gap-2 font-[family-name:var(--font-plex-mono)] text-[0.8rem] uppercase tracking-[0.16em] text-site-accent">
          <span aria-hidden className="h-1.5 w-1.5 bg-[#CFDC5A]" />
          Error 404
        </p>
        <h1 className="mt-4 max-w-[40rem] text-[2.6rem] font-light leading-[1.08] tracking-[-0.03em] md:text-[3.6rem]">
          This page has gone off the line.
        </h1>
        <p className="mt-5 max-w-[36rem] text-[1.1rem] leading-relaxed text-fg-secondary">
          The address may be mistyped, or the page may have moved. Try one of these instead.
        </p>
        <ul className="mt-9 flex flex-wrap gap-3">
          {LINKS.map(([label, href]) => (
            <li key={href}>
              <Link
                href={href}
                className={
                  href === "/"
                    ? "inline-flex min-h-11 items-center bg-[#CFDC5A] px-5 font-medium text-[#0C0C0C] transition-colors hover:bg-[#E1EA8C]"
                    : "inline-flex min-h-11 items-center border border-site-fg/15 px-5 font-medium text-fg-primary transition-colors hover:border-site-accent hover:text-site-accent"
                }
              >
                {label}
              </Link>
            </li>
          ))}
        </ul>
      </main>
    </div>
  );
}
