"use client";

import Image from "next/image";
import Link from "next/link";
import { ArrowLeft } from "lucide-react";
import { BrandLogo } from "@/components/v2/BrandMark";
import { Corners } from "@/components/v2/ui";
import { v2FontVariables } from "@/lib/fonts";

/**
 * Class for the root of every sign-in, password and demo-entry screen: the
 * dark/lime design of the website (.auth-v2 in globals.css remaps the app's
 * theme tokens; .dark turns on dark: variants inside).
 */
export const AUTH_SCOPE = `auth-v2 dark ${v2FontVariables}`;

/** Shared frame for the sign-in, sign-up and password pages. */
export function AuthCard({
  title,
  subtitle,
  children,
  footer,
  notice
}: {
  title: string;
  subtitle?: string;
  children: React.ReactNode;
  footer?: React.ReactNode;
  /** Message shown above the form (e.g. "your session expired"). */
  notice?: React.ReactNode;
}) {
  return (
    <div className="w-full max-w-[420px]">
      <Link
        href="/"
        className="v2-mono mb-6 inline-flex min-h-9 items-center gap-1.5 text-[0.62rem] text-white/55 hover:text-[#CFDC5A]"
        data-testid="link-home"
      >
        <ArrowLeft size={13} aria-hidden />
        Back to home
      </Link>
      <div className="mb-8 lg:hidden">
        <BrandLogo height={32} tone="onDark" />
      </div>
      <div className="relative flex flex-col gap-5 border border-white/10 bg-[#141414] p-6 sm:p-8">
        <Corners />
        <div>
          <h1 className="text-[1.9rem] font-light leading-[1.1] tracking-[-0.03em] text-white">{title}</h1>
          {subtitle && <p className="mt-2 text-[0.95rem] leading-relaxed text-white/60">{subtitle}</p>}
        </div>
        {notice}
        {children}
      </div>
      {footer && <div className="mt-6 text-center text-[0.9rem] text-white/60">{footer}</div>}
    </div>
  );
}

const POINTS = [
  { title: "Live floor view", body: "Line board, sensors, QC and floor alerts from the API." },
  { title: "Role-checked actions", body: "Every decision is checked by the server against your role." },
  { title: "Audited changes", body: "Approvals, settings and role changes are written to an append-only log." }
];

/** Full-page layout used by every auth page: brand panel + form. */
export function AuthPage({ children }: { children: React.ReactNode }) {
  return (
    <div className={`${AUTH_SCOPE} grid min-h-[100dvh] lg:grid-cols-[minmax(0,1fr)_minmax(0,1.05fr)]`}>
      <aside className="relative hidden overflow-hidden border-r border-white/10 lg:flex lg:flex-col lg:justify-between lg:p-12 xl:p-14">
        {/* The website's sewing footage, still and greyed, behind the panel. */}
        <Image src="/v2/sewing-poster.webp" alt="" fill priority sizes="50vw" className="v2-gray object-cover opacity-60" />
        <div aria-hidden className="absolute inset-0 bg-gradient-to-t from-[#0C0C0C] via-[#0C0C0C]/75 to-[#0C0C0C]/40" />
        <Link href="/" aria-label="BunonBrain home" className="relative w-fit">
          <BrandLogo height={36} tone="onDark" />
        </Link>
        <div className="relative max-w-md">
          <p className="v2-mono flex items-center gap-2 text-[0.62rem] text-[#CFDC5A]">
            <span aria-hidden className="size-1.5 bg-[#CFDC5A]" />
            Sign in to your factory
          </p>
          <p className="mt-5 text-[2.6rem] font-light leading-[1.04] tracking-[-0.035em] text-white">
            The brain of a <span className="text-[#CFDC5A]">garment factory.</span>
          </p>
          <ul className="mt-10 border-t border-white/10">
            {POINTS.map((p, i) => (
              <li key={p.title} className="grid grid-cols-[2.5rem_1fr] gap-3 border-b border-white/10 py-4">
                <span className="v2-mono pt-0.5 text-[0.62rem] text-white/45">{String(i + 1).padStart(2, "0")}</span>
                <span>
                  <span className="block text-[0.98rem] text-white">{p.title}</span>
                  <span className="mt-0.5 block text-[0.86rem] leading-relaxed text-white/55">{p.body}</span>
                </span>
              </li>
            ))}
          </ul>
        </div>
        <p className="v2-mono relative text-[0.55rem] leading-relaxed text-white/40">
          Short-lived token in memory · HttpOnly refresh cookie
        </p>
      </aside>
      <main className="flex items-center justify-center px-5 py-12">{children}</main>
    </div>
  );
}

/** Same shape the API's validator accepts: something@something.tld, no spaces. */
export const EMAIL_SHAPE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export const linkClass = "text-accent font-medium hover:underline underline-offset-2";
