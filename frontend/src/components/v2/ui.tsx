import Link from "next/link";
import type { ReactNode } from "react";
import { ArrowRight } from "lucide-react";
import { cn } from "@/lib/cn";

/** Four lime squares at the corners of the nearest positioned parent. */
export function Corners({ inset = -3 }: { inset?: number }) {
  const s = { margin: 0 } as const;
  return (
    <>
      <span aria-hidden className="v2-corner" style={{ ...s, left: inset, top: inset }} />
      <span aria-hidden className="v2-corner" style={{ ...s, right: inset, top: inset }} />
      <span aria-hidden className="v2-corner" style={{ ...s, left: inset, bottom: inset }} />
      <span aria-hidden className="v2-corner" style={{ ...s, right: inset, bottom: inset }} />
    </>
  );
}

/** "• OVERVIEW": the small label that opens every section. */
export function Kicker({ children, className, dark = true }: { children: ReactNode; className?: string; dark?: boolean }) {
  return (
    <p className={cn("v2-mono flex items-center gap-2 text-[0.66rem]", dark ? "text-site-fg/55" : "text-black/50", className)}>
      <span aria-hidden className="size-1 bg-[rgb(var(--v2-lime))]" />
      {children}
    </p>
  );
}

/** A lime tag such as "L01 · SENSES". */
export function Tag({ children, className }: { children: ReactNode; className?: string }) {
  return <span className={cn("v2-mono v2-bg-lime inline-flex items-center px-1.5 py-0.5 text-[0.6rem] font-medium", className)}>{children}</span>;
}

/** The lime button with its arrow box, as in the reference. */
export function LimeButton({ href, children, className }: { href: string; children: ReactNode; className?: string }) {
  return (
    <Link href={href} className={cn("group inline-flex min-h-11 items-stretch text-[0.88rem] font-medium text-[rgb(var(--v2-ink))]", className)}>
      <span className="v2-bg-lime inline-flex items-center px-4">{children}</span>
      <span aria-hidden className="ml-px inline-flex w-11 items-center justify-center bg-[rgb(var(--v2-lime))] transition-[background-color] group-hover:bg-site-lime-hover">
        <ArrowRight size={16} className="transition-transform group-hover:translate-x-0.5" />
      </span>
    </Link>
  );
}

/** "[ See how it works → ]" */
export function BracketLink({ href, children, className, dark = true }: { href: string; children: ReactNode; className?: string; dark?: boolean }) {
  return (
    <Link
      href={href}
      className={cn("v2-mono inline-flex min-h-11 items-center gap-2 text-[0.68rem] transition-colors", dark ? "text-site-fg/75 hover:text-site-accent" : "text-black/65 hover:text-black", className)}
    >
      [ <span>{children}</span> <ArrowRight size={12} aria-hidden /> ]
    </Link>
  );
}
