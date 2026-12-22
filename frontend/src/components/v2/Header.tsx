"use client";

import Image from "next/image";
import Link from "next/link";
import { useEffect, useId, useRef, useState } from "react";
import { ArrowRight, ChevronDown, Minus, Plus } from "lucide-react";
import { BrandLogo } from "./BrandMark";
import { cn } from "@/lib/cn";
import { LimeButton } from "./ui";

interface Item {
  label: string;
  links: { label: string; note?: string; href: string }[];
  card: { img: string; alt: string; text: string; href: string; cta: string };
}

const MENU: Item[] = [
  {
    label: "How it works",
    links: [
      { label: "Overview", note: "What BunonBrain does for a factory", href: "/v2#overview" },
      { label: "One signal, one decision", note: "Sense, think, act", href: "/v2#how" },
      { label: "Five layers", note: "Senses, memory, thinking, actions, guard", href: "/v2#layers" },
      { label: "Inside a decision", note: "What comes back, and why", href: "/v2#decision" },
    ],
    card: { img: "/v2/layer-needle.webp", alt: "Close-up of a sewing machine needle", text: "Inside a decision: what comes back, and why to trust it.", href: "/v2#decision", cta: "See a sample" },
  },
  {
    label: "Platform",
    links: [
      { label: "The Factory Brain", note: "Eighteen connected parts, one core", href: "/platform" },
      { label: "Impact", note: "What changes at every desk", href: "/impact" },
      { label: "Why BunonBrain", note: "Not another ERP", href: "/why-bunonbrain" },
      { label: "All modules", note: "Every part, with its status", href: "/product" },
    ],
    card: { img: "/v2/layer-plate.webp", alt: "A sewing machine's needle plate", text: "Follow one signal from the floor to a recorded decision.", href: "/platform", cta: "Explore the brain" },
  },
  {
    label: "Who it is for",
    links: [
      { label: "Owners & management", note: "The whole factory on one screen", href: "/solutions/analytics-intelligence" },
      { label: "Production & IE", note: "Lines, plans and bottlenecks", href: "/solutions/production-management" },
      { label: "Quality", note: "Defects caught at the line", href: "/solutions/quality-management" },
      { label: "Commercial & compliance", note: "Documents checked before the bank", href: "/solutions/commercial-compliance" },
    ],
    card: { img: "/v2/layer-hands.webp", alt: "An operator guiding fabric under the needle", text: "Every desk of the plant gets its own home page.", href: "/solutions", cta: "All solutions" },
  },
];

export function Header() {
  const [open, setOpen] = useState<string | null>(null);
  const [mobile, setMobile] = useState(false);
  const [section, setSection] = useState<string | null>(MENU[0].label);
  const [scrolled, setScrolled] = useState(false);
  const ref = useRef<HTMLDivElement>(null);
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

  return (
    <header ref={ref} className={cn("fixed inset-x-0 top-0 z-40 transition-colors duration-300", scrolled || open || mobile ? "bg-[rgb(var(--v2-ink))]/95 backdrop-blur" : "bg-transparent")}>
      {/* Announcement bar */}
      <div className="hidden border-b border-white/10 md:block">
        <div className="mx-auto flex h-9 max-w-[1440px] items-center justify-between px-6 text-[0.72rem] text-white/60 lg:px-10">
          <p className="flex items-center gap-2">
            <span aria-hidden className="size-1 bg-[rgb(var(--v2-lime))]" />
            For garment factories in Bangladesh. The live demo opens without a password.
            <Link href="/explore-demo" className="v2-lime inline-flex items-center gap-1 hover:underline">
              Explore Judge Demo <ArrowRight size={12} aria-hidden />
            </Link>
          </p>
          <ul className="flex items-center gap-5">
            <li><Link href="/faq" className="hover:text-white">FAQ</Link></li>
            <li><Link href="/login" className="hover:text-white">Sign in</Link></li>
            <li><Link href="/" className="hover:text-white">Classic site</Link></li>
          </ul>
        </div>
      </div>

      {/* Main bar */}
      <div className="mx-auto flex h-16 max-w-[1440px] items-center gap-8 px-6 lg:px-10">
        <Link href="/v2" aria-label="BunonBrain home" className="inline-flex min-h-11 shrink-0 items-center text-white" onClick={close}>
          <BrandLogo height={34} tone="onDark" />
        </Link>

        <nav aria-label="Main" className="hidden lg:block">
          <ul className="flex items-center gap-1">
            {MENU.map((m) => {
              const isOpen = open === m.label;
              return (
                <li key={m.label}>
                  <button
                    type="button"
                    aria-expanded={isOpen}
                    aria-controls={`${id}-${m.label}`}
                    onClick={() => setOpen(isOpen ? null : m.label)}
                    className={cn("inline-flex min-h-11 items-center gap-1 px-3 text-[0.84rem] transition-colors", isOpen ? "text-[rgb(var(--v2-lime))]" : "text-white/75 hover:text-white")}
                  >
                    {m.label}
                    <ChevronDown size={14} aria-hidden className={cn("transition-transform", isOpen && "rotate-180")} />
                  </button>
                </li>
              );
            })}
            <li>
              <Link href="/impact" className="inline-flex min-h-11 items-center px-3 text-[0.84rem] text-white/75 hover:text-white">
                Impact
              </Link>
            </li>
          </ul>
        </nav>

        <div className="ml-auto hidden items-center gap-5 lg:flex">
          <Link href="/contact" className="text-[0.84rem] text-white/75 hover:text-white">
            Contact
          </Link>
          <LimeButton href="/demo">Request a demo</LimeButton>
        </div>

        <button
          type="button"
          className="v2-mono ml-auto inline-flex min-h-11 items-center gap-2 border border-white/20 px-3 text-[0.68rem] text-white lg:hidden"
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
      {MENU.map(
        (m) =>
          open === m.label && (
            <div key={m.label} id={`${id}-${m.label}`} className="hidden border-y border-white/10 bg-[rgb(var(--v2-ink))] lg:block">
              <div className="mx-auto grid max-w-[1440px] grid-cols-[minmax(0,0.9fr)_minmax(0,1.4fr)_minmax(0,1fr)] gap-10 px-10 py-9">
                <div>
                  <p className="v2-mono text-[0.62rem] text-white/45">{m.label}</p>
                  <p className="mt-3 text-[1.35rem] font-light leading-snug">
                    {m.label === "How it works" ? "Five layers, one brain." : m.label === "Platform" ? "One brain for the whole factory." : "A desk for every role."}
                  </p>
                </div>
                <ul className="divide-y divide-white/10 border-y border-white/10">
                  {m.links.map((l) => (
                    <li key={l.href}>
                      <Link href={l.href} onClick={close} className="group flex items-center justify-between gap-6 py-3.5">
                        <span>
                          <span className="block text-[0.95rem] group-hover:text-[rgb(var(--v2-lime))]">{l.label}</span>
                          {l.note && <span className="mt-0.5 block text-[0.78rem] text-white/45">{l.note}</span>}
                        </span>
                        <ArrowRight size={15} aria-hidden className="text-white/40 transition-transform group-hover:translate-x-0.5 group-hover:text-[rgb(var(--v2-lime))]" />
                      </Link>
                    </li>
                  ))}
                </ul>
                <Link href={m.card.href} onClick={close} className="group block">
                  <div className="relative aspect-[16/10] overflow-hidden border border-white/10">
                    <Image src={m.card.img} alt={m.card.alt} fill sizes="380px" className="v2-gray object-cover transition-transform duration-700 group-hover:scale-[1.03]" />
                  </div>
                  <p className="mt-3 text-[0.88rem] text-white/75">{m.card.text}</p>
                  <p className="v2-mono mt-2 text-[0.62rem] text-white/50 group-hover:text-[rgb(var(--v2-lime))]">[ {m.card.cta} → ]</p>
                </Link>
              </div>
            </div>
          ),
      )}

      {/* Phone menu */}
      {mobile && (
        <div id={`${id}-mobile`} className="h-[calc(100dvh-4rem)] overflow-y-auto border-t border-white/10 bg-[rgb(var(--v2-ink))] px-6 pb-10 lg:hidden">
          <ul className="divide-y divide-white/10">
            {MENU.map((m) => (
              <li key={m.label}>
                <button
                  type="button"
                  aria-expanded={section === m.label}
                  onClick={() => setSection(section === m.label ? null : m.label)}
                  className={cn("flex min-h-14 w-full items-center justify-between text-[1.05rem]", section === m.label && "text-[rgb(var(--v2-lime))]")}
                >
                  {m.label}
                  {section === m.label ? <Minus size={16} aria-hidden /> : <Plus size={16} aria-hidden />}
                </button>
                {section === m.label && (
                  <ul className="pb-4">
                    {m.links.map((l) => (
                      <li key={l.href}>
                        <Link href={l.href} onClick={close} className="flex min-h-10 items-center text-[0.92rem] text-white/65">
                          {l.label}
                        </Link>
                      </li>
                    ))}
                  </ul>
                )}
              </li>
            ))}
            <li>
              <Link href="/impact" onClick={close} className="flex min-h-14 items-center text-[1.05rem]">
                Impact
              </Link>
            </li>
          </ul>
          <div className="mt-8 grid gap-3">
            <LimeButton href="/demo" className="w-full [&>span:first-child]:flex-1">
              Request a demo
            </LimeButton>
            <Link href="/explore-demo" onClick={close} className="inline-flex min-h-11 items-center justify-center border border-white/20 text-[0.9rem]">
              Explore Judge Demo
            </Link>
          </div>
          <p className="v2-mono mt-8 flex gap-5 text-[0.62rem] text-white/45">
            <Link href="/login">Sign in</Link>
            <Link href="/faq">FAQ</Link>
            <Link href="/contact">Contact</Link>
            <Link href="/">Classic site</Link>
          </p>
        </div>
      )}
    </header>
  );
}
