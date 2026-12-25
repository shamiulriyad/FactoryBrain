"use client";

import Image from "next/image";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { useEffect, useId, useRef, useState } from "react";
import { ArrowRight, ChevronDown, Minus, Plus } from "lucide-react";
import { NAV, type NavMenu } from "@/content/site/navigation";
import { cn } from "@/lib/cn";
import { BrandLogo } from "./BrandMark";
import { ThemeToggle } from "./ThemeToggle";
import { LimeButton } from "./ui";

/** What each dropdown says on its left, and the picture card on its right. */
const PANEL: Record<string, { intro: string; img: string; alt: string; card?: { title: string; body: string; href: string; cta: string } }> = {
  Platform: { intro: "One brain for the whole factory.", img: "/v2/layer-needle.webp", alt: "Close-up of a sewing machine needle" },
  Solutions: { intro: "A desk for every part of the plant.", img: "/v2/layer-hands.webp", alt: "An operator guiding fabric under the needle" },
  Resources: {
    intro: "Learn it, get help, read the docs.",
    img: "/v2/layer-plate.webp",
    alt: "A sewing machine's needle plate",
    card: { title: "Resource center", body: "Articles, guides and documentation in one place.", href: "/resources", cta: "Open resources" },
  },
  Company: {
    intro: "Built in Dhaka, for Bangladesh's garment industry.",
    img: "/v2/sewing-poster.webp",
    alt: "A sewing machine at work",
    card: { title: "About BunonBrain", body: "Who we are, why we build it, and how to reach us.", href: "/about", cta: "About us" },
  },
};

const isActive = (m: NavMenu, path: string) =>
  m.href ? path.startsWith(m.href) : (m.groups ?? []).some((g) => g.links.some((l) => l.href !== "/" && path.startsWith(l.href)));

export function Header() {
  // When Vercel renders the homepage on the server (ISR), the path can come
  // back as "/index" while the browser sees "/". Treat both as home so the
  // server HTML and the browser render agree.
  const path = (usePathname() ?? "/").replace(/\/index$/, "") || "/";
  const home = path === "/";
  const [open, setOpen] = useState<string | null>(null);
  const [mobile, setMobile] = useState(false);
  const [section, setSection] = useState<string | null>(null);
  const [scrolled, setScrolled] = useState(false);
  const ref = useRef<HTMLElement>(null);
  const id = useId();

  useEffect(() => {
    const onScroll = () => setScrolled(window.scrollY > 40);
    onScroll();
    window.addEventListener("scroll", onScroll, { passive: true });
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setOpen(null);
        setMobile(false);
      }
    };
    const onDown = (e: PointerEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(null);
    };
    document.addEventListener("keydown", onKey);
    document.addEventListener("pointerdown", onDown);
    return () => {
      window.removeEventListener("scroll", onScroll);
      document.removeEventListener("keydown", onKey);
      document.removeEventListener("pointerdown", onDown);
    };
  }, []);

  // A new page closes the menus.
  useEffect(() => {
    setOpen(null);
    setMobile(false);
  }, [path]);

  useEffect(() => {
    document.documentElement.style.overflow = mobile ? "hidden" : "";
    return () => {
      document.documentElement.style.overflow = "";
    };
  }, [mobile]);

  const close = () => {
    setOpen(null);
    setMobile(false);
  };
  // Over the homepage video the bar is clear until you scroll; on every other page it is solid.
  const solid = !home || scrolled || open || mobile;

  return (
    <>
      <header ref={ref} className={cn("fixed inset-x-0 top-0 z-40 text-site-fg transition-colors duration-300", solid ? "bg-site-bg/95 backdrop-blur" : "bg-transparent")}>
        {/* Announcement bar */}
        <div className="hidden border-b border-site-fg/10 md:block">
          <div className="mx-auto flex h-9 max-w-[1440px] items-center justify-between px-6 text-[0.72rem] text-site-fg/60 lg:px-10">
            <p className="flex items-center gap-2">
              <span aria-hidden className="size-1 bg-[rgb(var(--v2-lime))]" />
              For garment factories in Bangladesh. The live demo opens without a password.
              <Link href="/explore-demo" className="v2-lime inline-flex items-center gap-1 hover:underline">
                Explore Judge Demo <ArrowRight size={12} aria-hidden />
              </Link>
            </p>
            <ul className="flex items-center gap-5">
              <li><Link href="/faq" className="hover:text-site-fg">FAQ</Link></li>
              <li><Link href="/support" className="hover:text-site-fg">Support</Link></li>
              <li><Link href="/login" className="hover:text-site-fg">Sign in</Link></li>
              <li><ThemeToggle className="hover:text-site-fg" /></li>
            </ul>
          </div>
        </div>

        {/* Main bar */}
        <div className="mx-auto flex h-16 max-w-[1440px] items-center gap-6 px-6 lg:px-10 xl:gap-8">
          <Link href="/" aria-label="BunonBrain home" className="inline-flex min-h-11 shrink-0 items-center" onClick={close}>
            <BrandLogo height={34} tone="auto" />
          </Link>

          <nav aria-label="Main" className="hidden lg:block">
            <ul className="flex items-center gap-0.5">
              {NAV.map((m) => {
                const active = isActive(m, path);
                if (m.href) {
                  return (
                    <li key={m.label}>
                      <Link
                        href={m.href}
                        aria-current={active ? "page" : undefined}
                        className={cn("inline-flex min-h-11 items-center px-3 text-[0.84rem]", active ? "text-site-accent" : "text-site-fg/75 hover:text-site-fg")}
                      >
                        {m.label}
                      </Link>
                    </li>
                  );
                }
                const isOpen = open === m.label;
                return (
                  <li key={m.label}>
                    <button
                      type="button"
                      aria-expanded={isOpen}
                      aria-controls={`${id}-${m.label}`}
                      onClick={() => setOpen(isOpen ? null : m.label)}
                      className={cn("inline-flex min-h-11 items-center gap-1 px-3 text-[0.84rem] transition-colors", isOpen || active ? "text-site-accent" : "text-site-fg/75 hover:text-site-fg")}
                    >
                      {m.label}
                      <ChevronDown size={14} aria-hidden className={cn("transition-transform", isOpen && "rotate-180")} />
                    </button>
                  </li>
                );
              })}
            </ul>
          </nav>

          <div className="ml-auto hidden items-center gap-5 lg:flex">
            <Link href="/contact" className="text-[0.84rem] text-site-fg/75 hover:text-site-fg">
              Contact
            </Link>
            <LimeButton href="/demo">Request a demo</LimeButton>
          </div>

          <button
            type="button"
            className="v2-mono ml-auto inline-flex min-h-11 items-center gap-2 border border-site-fg/20 px-3 text-[0.68rem] lg:hidden"
            aria-expanded={mobile}
            aria-controls={`${id}-mobile`}
            onClick={() => setMobile((v) => !v)}
          >
            {mobile ? "Close" : "Menu"}
            <span aria-hidden className="flex flex-col gap-[3px]">
              <span className="block h-px w-3.5 bg-current" />
              <span className="block h-px w-3.5 bg-current" />
            </span>
          </button>
        </div>

        {/* Desktop dropdown */}
        {NAV.map((m) => {
          if (open !== m.label || !m.groups) return null;
          const p = PANEL[m.label];
          const card = m.feature ? { title: m.feature.title, body: m.feature.body, href: m.feature.href, cta: m.feature.cta } : p?.card;
          return (
            <div key={m.label} id={`${id}-${m.label}`} className="hidden max-h-[calc(100dvh-6.25rem)] overflow-y-auto border-y border-site-fg/10 bg-site-bg lg:block">
              <div className="mx-auto grid max-w-[1440px] grid-cols-[minmax(0,0.75fr)_minmax(0,1fr)_minmax(0,1fr)_minmax(0,0.95fr)] gap-10 px-10 py-9">
                <div>
                  <p className="v2-mono text-[0.62rem] text-site-fg/45">{m.label}</p>
                  <p className="mt-3 text-[1.35rem] font-light leading-snug">{p?.intro}</p>
                </div>
                {m.groups.map((g) => (
                  <div key={g.title}>
                    <p className="v2-mono text-[0.58rem] text-site-fg/40">{g.title}</p>
                    <ul className="mt-3 divide-y divide-site-fg/10 border-y border-site-fg/10">
                      {g.links.map((l) => (
                        <li key={l.href}>
                          <Link href={l.href} onClick={close} className="group flex items-center justify-between gap-4 py-2.5">
                            <span className="min-w-0">
                              <span className="block text-[0.9rem] group-hover:text-site-accent">{l.label}</span>
                              {l.description && <span className="mt-0.5 block truncate text-[0.74rem] text-site-fg/45">{l.description}</span>}
                            </span>
                            <ArrowRight size={14} aria-hidden className="shrink-0 text-site-fg/35 transition-transform group-hover:translate-x-0.5 group-hover:text-site-accent" />
                          </Link>
                        </li>
                      ))}
                    </ul>
                  </div>
                ))}
                {card && p && (
                  <Link href={card.href} onClick={close} className="group block">
                    <div className="relative aspect-[16/10] overflow-hidden border border-site-fg/10">
                      <Image src={p.img} alt={p.alt} fill sizes="340px" className="v2-gray object-cover transition-transform duration-700 group-hover:scale-[1.03]" />
                      {m.feature && <span className="v2-mono v2-bg-lime absolute left-2 top-2 px-1.5 py-0.5 text-[0.55rem]">{m.feature.eyebrow}</span>}
                    </div>
                    <p className="mt-3 text-[0.95rem]">{card.title}</p>
                    <p className="mt-1 text-[0.8rem] text-site-fg/55">{card.body}</p>
                    <p className="v2-mono mt-2 text-[0.62rem] text-site-fg/50 group-hover:text-site-accent">[ {card.cta} → ]</p>
                  </Link>
                )}
              </div>
            </div>
          );
        })}

        {/* Phone menu */}
        {mobile && (
          <div id={`${id}-mobile`} className="h-[calc(100dvh-4rem)] overflow-y-auto border-t border-site-fg/10 bg-site-bg px-6 pb-10 lg:hidden">
            <ul className="divide-y divide-site-fg/10">
              {NAV.map((m) =>
                m.href ? (
                  <li key={m.label}>
                    <Link href={m.href} onClick={close} className="flex min-h-14 items-center text-[1.05rem]">
                      {m.label}
                    </Link>
                  </li>
                ) : (
                  <li key={m.label}>
                    <button
                      type="button"
                      aria-expanded={section === m.label}
                      onClick={() => setSection(section === m.label ? null : m.label)}
                      className={cn("flex min-h-14 w-full items-center justify-between text-[1.05rem]", section === m.label && "text-site-accent")}
                    >
                      {m.label}
                      {section === m.label ? <Minus size={16} aria-hidden /> : <Plus size={16} aria-hidden />}
                    </button>
                    {section === m.label && (
                      <div className="space-y-5 pb-5">
                        {m.groups?.map((g) => (
                          <div key={g.title}>
                            <p className="v2-mono text-[0.58rem] text-site-fg/40">{g.title}</p>
                            <ul className="mt-1">
                              {g.links.map((l) => (
                                <li key={l.href}>
                                  <Link href={l.href} onClick={close} className="flex min-h-10 items-center text-[0.92rem] text-site-fg/70">
                                    {l.label}
                                  </Link>
                                </li>
                              ))}
                            </ul>
                          </div>
                        ))}
                      </div>
                    )}
                  </li>
                ),
              )}
            </ul>
            <div className="mt-8 grid gap-3">
              <LimeButton href="/demo" className="w-full [&>span:first-child]:flex-1">
                Request a demo
              </LimeButton>
              <Link href="/explore-demo" onClick={close} className="inline-flex min-h-11 items-center justify-center border border-site-fg/20 text-[0.9rem]">
                Explore Judge Demo
              </Link>
            </div>
            <p className="v2-mono mt-8 flex flex-wrap gap-5 text-[0.62rem] text-site-fg/45">
              <Link href="/login">Sign in</Link>
              <Link href="/contact">Contact</Link>
              <Link href="/faq">FAQ</Link>
              <Link href="/support">Support</Link>
            </p>
            {/* From md up the switch is in the bar above. */}
            <ThemeToggle className="v2-mono mt-4 min-h-11 text-[0.62rem] text-site-fg/60 md:hidden" />
          </div>
        )}
      </header>
      {/* Pages other than the homepage start below the fixed bar. */}
      {!home && <div aria-hidden className="h-16 md:h-[6.3125rem]" />}
    </>
  );
}
