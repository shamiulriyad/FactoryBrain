"use client";

import { useEffect, useRef, useState } from "react";
import { ArrowDown, ArrowUp } from "lucide-react";
import { Corners, Kicker, LimeButton } from "@/components/v2/ui";
import { ROLE_GROUPS } from "@/content/site/facts";
import { DECISIONS, FIRST_SCENE, GROUP_BN, PLACES, ROLE_BN, SCENES, UI, num, type Lang, type RoleName } from "@/content/site/dayStory";
import { cn } from "@/lib/cn";
import { FactoryCutaway } from "./FactoryCutaway";

const roleName = (r: string, lang: Lang) => (lang === "bn" ? (ROLE_BN[r as RoleName] ?? r) : r);

/** The whole /one-day page: the story beside a picture of the factory that follows it. */
export function DayStory() {
  const [lang, setLang] = useState<Lang>("en");
  const [index, setIndex] = useState(0);
  const refs = useRef<(HTMLElement | null)[]>([]);

  // A link can open the story in Bangla: /one-day?lang=bn.
  useEffect(() => {
    if (new URLSearchParams(window.location.search).get("lang") === "bn") setLang("bn");
  }, []);

  // The scene crossing a line a little below the middle of the screen is the current one.
  useEffect(() => {
    const io = new IntersectionObserver(
      (entries) => {
        for (const e of entries) if (e.isIntersecting) setIndex(refs.current.indexOf(e.target as HTMLElement));
      },
      { rootMargin: "-60% 0px -40% 0px" },
    );
    for (const el of refs.current) if (el) io.observe(el);
    return () => io.disconnect();
  }, []);

  const go = (i: number) => {
    const calm = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    refs.current[i]?.scrollIntoView({ behavior: calm ? "auto" : "smooth", block: "start" });
  };

  const t = (k: keyof typeof UI) => UI[k][lang];
  const scene = SCENES[index];
  const tight = lang === "en" ? "tracking-[-0.03em]" : "";

  return (
    <div lang={lang} className={cn("v2-root", lang === "bn" && "story-bn")}>
      {/* Opening */}
      <header className="border-b border-site-fg/10">
        <div className="mx-auto max-w-[1440px] px-6 pb-14 pt-12 lg:px-10 lg:pb-20 lg:pt-16">
          <div className="flex flex-wrap items-center justify-between gap-4">
            <Kicker className="text-[0.72rem]">{t("kicker")}</Kicker>
            <div role="group" aria-label={t("language")} className="inline-flex border border-site-fg/20">
              {(["en", "bn"] as const).map((l) => (
                <button
                  key={l}
                  type="button"
                  lang={l}
                  aria-pressed={lang === l}
                  onClick={() => setLang(l)}
                  className={cn("min-h-11 px-4 text-[0.9rem]", lang === l ? "v2-bg-lime" : "text-site-fg/70 hover:text-site-fg")}
                >
                  {l === "en" ? "English" : "বাংলা"}
                </button>
              ))}
            </div>
          </div>
          <h1 className={cn("mt-8 max-w-[18ch] text-[2.6rem] font-light leading-[1.08] sm:text-[3.6rem] lg:text-[4.6rem]", tight)}>{t("title")}</h1>
          <p className="mt-6 max-w-[40rem] text-[1.08rem] leading-[1.7] text-site-fg/70">{t("lead")}</p>
          <div className="mt-8 flex flex-wrap items-center gap-x-6 gap-y-3">
            <button type="button" onClick={() => go(0)} className="v2-bg-lime inline-flex min-h-11 items-center gap-2 px-5 text-[0.95rem] font-medium hover:bg-site-lime-hover">
              {t("start")} <ArrowDown size={16} aria-hidden />
            </button>
            <a href="#roles" className="inline-flex min-h-11 items-center text-[0.95rem] text-site-fg/75 underline-offset-4 hover:text-site-accent hover:underline">
              {t("find")}
            </a>
          </div>
        </div>
      </header>

      {/* The day */}
      <div className="mx-auto grid max-w-[1440px] grid-cols-1 lg:grid-cols-[minmax(0,1.1fr)_minmax(0,1fr)] lg:gap-14 lg:px-10">
        <div className="sticky top-16 z-20 self-start border-b border-site-fg/15 bg-site-bg px-6 pb-3 pt-2 md:top-[6.3125rem] lg:border-0 lg:px-0 lg:py-8" data-testid="story-stage" data-scene={scene.id}>
          <FactoryCutaway scenes={SCENES} index={index} lang={lang} className="mx-auto h-[24vh] w-full max-w-[720px] sm:h-[32vh] lg:h-[min(100vh_-_21rem,37rem)]" />
          <div className="mx-auto mt-2 flex max-w-[720px] items-end justify-between gap-4 lg:mt-5">
            <div className="min-w-0">
              <p className={cn("text-[1.7rem] font-light leading-none tabular-nums lg:text-[2.8rem]", tight)}>{num(scene.time, lang)}</p>
              <p className="mt-1.5 truncate text-[0.82rem] text-site-fg/70 lg:text-[0.95rem]">{PLACES[scene.place][lang]}</p>
            </div>
            <div className="text-right">
              <p className={cn("text-[1.7rem] font-light leading-none tabular-nums lg:text-[2.8rem]", tight, scene.left === 0 && "v2-lime")} data-testid="story-left">{num(scene.left, lang)}</p>
              <p className="mt-1.5 text-[0.82rem] text-site-fg/70 lg:text-[0.95rem]">{scene.left ? t("left") : t("allSewn")}</p>
            </div>
          </div>
          <div className="mx-auto mt-3 flex max-w-[720px] items-center gap-3 lg:mt-5">
            <div aria-hidden className="flex flex-1 gap-1">
              {SCENES.map((s, i) => (
                <span key={s.id} className={cn("h-1 flex-1 transition-colors duration-500", i <= index ? "bg-[rgb(var(--v2-lime))]" : "bg-site-fg/15")} />
              ))}
            </div>
            <div className="hidden gap-1 lg:flex">
              <button type="button" aria-label={t("prev")} disabled={index === 0} onClick={() => go(index - 1)} className="inline-flex size-11 items-center justify-center border border-site-fg/20 hover:border-site-accent hover:text-site-accent disabled:pointer-events-none disabled:opacity-35">
                <ArrowUp size={16} aria-hidden />
              </button>
              <button type="button" aria-label={t("next")} disabled={index === SCENES.length - 1} onClick={() => go(index + 1)} className="inline-flex size-11 items-center justify-center border border-site-fg/20 hover:border-site-accent hover:text-site-accent disabled:pointer-events-none disabled:opacity-35">
                <ArrowDown size={16} aria-hidden />
              </button>
            </div>
          </div>
        </div>

        <ol className="px-6 lg:px-0 lg:pb-[20vh]">
          {SCENES.map((s, i) => (
            <li
              key={s.id}
              id={s.id}
              ref={(el) => {
                refs.current[i] = el;
              }}
              className="scroll-mt-[calc(24vh+10rem)] border-b border-site-fg/10 py-12 last:border-0 sm:scroll-mt-[calc(32vh+13rem)] lg:min-h-[74vh] lg:scroll-mt-[6.3125rem] lg:py-16"
            >
              <p className="text-[0.95rem] tabular-nums text-site-accent">
                <time dateTime={s.time}>{num(s.time, lang)}</time>
                <span className="text-site-fg/60"> · {PLACES[s.place][lang]}</span>
              </p>
              <h2 className={cn("mt-3 text-[1.9rem] font-light leading-[1.15] sm:text-[2.4rem]", tight)}>{s.title[lang]}</h2>
              <p className="mt-4 max-w-[36rem] text-[1.1rem] leading-[1.7] text-site-fg/85">{s.story[lang]}</p>
              <ul className="mt-8 max-w-[38rem] space-y-6">
                {s.beats.map((b) => {
                  const system = b.who === "BunonBrain";
                  return (
                    <li key={b.who} className={cn("border-l-2 pl-4", system ? "border-[rgb(var(--v2-lime))]" : "border-site-fg/20")}>
                      <p className="flex flex-wrap items-center gap-2 text-[0.92rem] font-medium">
                        <span className={system ? "text-site-accent" : "text-site-fg"}>{system ? "BunonBrain" : roleName(b.who, lang)}</span>
                        {b.decides && <span className="v2-bg-lime px-1.5 py-0.5 text-[0.74rem] leading-tight">{t("decides")}</span>}
                      </p>
                      <p className="mt-1 text-[1rem] leading-[1.65] text-site-fg/70">{b.text[lang]}</p>
                    </li>
                  );
                })}
              </ul>
            </li>
          ))}
        </ol>
      </div>

      {/* What the day came to */}
      <section aria-labelledby="day-end" className="border-t border-site-fg/10 bg-site-alt">
        <div className="mx-auto max-w-[1440px] px-6 py-20 lg:px-10 lg:py-28">
          <h2 id="day-end" className={cn("max-w-[22ch] text-[2.1rem] font-light leading-[1.14] sm:text-[3rem]", tight)}>{t("endTitle")}</h2>
          <p className="mt-6 max-w-[42rem] text-[1.08rem] leading-[1.7] text-site-fg/70">{t("endBody")}</p>
          <dl className="mt-12 grid grid-cols-2 gap-x-6 gap-y-10 lg:grid-cols-4">
            {([[12000, "factShirts"], [500, "factCartons"], [DECISIONS, "factDecisions"], [Object.keys(ROLE_BN).length, "factRoles"]] as const).map(([n, k]) => (
              <div key={k} className="flex flex-col-reverse justify-end border-t border-site-fg/15 pt-4">
                <dt className="mt-2 text-[0.92rem] text-site-fg/70">{t(k)}</dt>
                <dd className={cn("text-[2.4rem] font-light leading-none tabular-nums sm:text-[3.2rem]", tight)}>{num(n, lang)}</dd>
              </div>
            ))}
          </dl>
        </div>
      </section>

      {/* Every role, and where it comes in */}
      <section id="roles" aria-labelledby="roles-title" className="scroll-mt-16 border-t border-site-fg/10 md:scroll-mt-[6.3125rem]">
        <div className="mx-auto max-w-[1440px] px-6 py-20 lg:px-10 lg:py-28">
          <h2 id="roles-title" className={cn("text-[2rem] font-light leading-[1.14] sm:text-[2.6rem]", tight)}>{t("rolesTitle")}</h2>
          <p className="mt-4 max-w-[36rem] text-[1.02rem] leading-[1.7] text-site-fg/70">{t("rolesLead")}</p>
          <div className="mt-12 grid gap-x-10 gap-y-10 sm:grid-cols-2 lg:grid-cols-3">
            {ROLE_GROUPS.map((g) => (
              <div key={g.group}>
                <h3 className="border-b border-site-fg/15 pb-3 text-[0.92rem] text-site-fg/60">{lang === "bn" ? (GROUP_BN[g.group] ?? g.group) : g.group}</h3>
                <ul>
                  {g.roles.map((r) => {
                    const s = FIRST_SCENE[r as RoleName];
                    if (!s) return null;
                    return (
                      <li key={r}>
                        <a href={`#${s.id}`} data-testid="story-role" className="flex min-h-11 items-center justify-between gap-4 py-2 text-[1rem] hover:text-site-accent">
                          <span>{roleName(r, lang)}</span>
                          <span className="tabular-nums text-site-fg/55">{num(s.time, lang)}</span>
                        </a>
                      </li>
                    );
                  })}
                </ul>
              </div>
            ))}
          </div>

          <div className="relative mt-20 grid items-center gap-8 bg-site-card px-6 py-10 ring-1 ring-site-fg/10 sm:px-10 lg:grid-cols-[minmax(0,1fr)_auto]">
            <Corners />
            <div>
              <h2 className={cn("text-[1.8rem] font-light leading-tight", tight)}>{t("tryTitle")}</h2>
              <p className="mt-3 max-w-[38rem] text-[1.02rem] leading-[1.7] text-site-fg/70">{t("tryBody")}</p>
            </div>
            <LimeButton href="/explore-demo">{t("tryButton")}</LimeButton>
          </div>
          <p className="mt-8 max-w-[46rem] text-[0.88rem] leading-[1.7] text-site-fg/60">{t("note")}</p>
        </div>
      </section>
    </div>
  );
}
