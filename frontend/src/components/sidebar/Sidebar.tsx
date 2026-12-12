"use client";

import Link from "next/link";
import { Logo, LogoSymbol } from "@/components/brand/Logo";
import { usePathname } from "next/navigation";
import { useCallback, useEffect, useRef, useState, type CSSProperties, useMemo } from "react";
import { ChevronDown, KeyRound, PanelLeftClose, Search, X } from "lucide-react";
import { cn } from "@/lib/cn";
import { appFontVariables } from "@/lib/fonts";
import { can, useAuthStore } from "@/lib/auth";
import { P, SCOPE_LABEL } from "@/lib/access";
import { useT } from "@/lib/useT";
import { useAppStore } from "@/store/app.store";
import { FOOTER_ITEMS, menuFor, isActivePath, navTestId, type NavItem, type FactoryOption, withFloors } from "@/lib/navigation";
import { useFloorStatus, usePendingCount } from "@/lib/useFloorStatus";
import { AccountMenu } from "./AccountMenu";
import { FactorySwitcher } from "./FactorySwitcher";
import { FooterActions } from "./FooterActions";
import { SidebarItem, type HintHandler } from "./SidebarItem";

/* ------------------------------------------------------------------ */
/* Collapsed / expanded, remembered per browser                        */
/* ------------------------------------------------------------------ */

const STORAGE_KEY = "bunonbrain:sidebar";
const NARROW = "(max-width: 1023.98px)";

function readPreference(): boolean | null {
  try {
    const v = window.localStorage.getItem(STORAGE_KEY);
    return v === "collapsed" ? true : v === "expanded" ? false : null;
  } catch {
    return null;
  }
}

function writePreference(collapsed: boolean) {
  try {
    window.localStorage.setItem(STORAGE_KEY, collapsed ? "collapsed" : "expanded");
  } catch {
    /* private mode or storage blocked: the choice just isn't remembered */
  }
}

/** Below 1024px the sidebar starts collapsed; above, it follows the saved choice. */
function useCollapsed(): [boolean, () => void] {
  const [collapsed, setCollapsed] = useState(() => {
    if (typeof window === "undefined") return false;
    if (window.matchMedia(NARROW).matches) return true;
    return readPreference() ?? false;
  });

  useEffect(() => {
    const mq = window.matchMedia(NARROW);
    const onChange = () => setCollapsed(mq.matches ? true : readPreference() ?? false);
    mq.addEventListener("change", onChange);
    return () => mq.removeEventListener("change", onChange);
  }, []);

  const toggle = useCallback(() => {
    setCollapsed((c) => {
      writePreference(!c);
      return !c;
    });
  }, []);

  return [collapsed, toggle];
}

/* ------------------------------------------------------------------ */
/* Collapsible groups                                                  */
/* ------------------------------------------------------------------ */

const GROUPS_KEY = "bunonbrain:sidebar-groups";
/** Long groups start closed so the menu fits a laptop screen; people open what they use. */
const DEFAULT_CLOSED: Record<string, boolean> = { floors: true, tools: true };

/** Which nav groups are closed, remembered in this browser (best effort). */
function useClosedGroups(): [Record<string, boolean>, (id: string) => void] {
  const [closed, setClosed] = useState<Record<string, boolean>>(() => {
    try {
      const raw = window.localStorage.getItem(GROUPS_KEY);
      if (raw) return JSON.parse(raw) as Record<string, boolean>;
    } catch {
      /* storage unavailable */
    }
    return DEFAULT_CLOSED;
  });
  const toggle = useCallback((id: string) => {
    setClosed((cur) => {
      const next = { ...cur, [id]: !cur[id] };
      try {
        window.localStorage.setItem(GROUPS_KEY, JSON.stringify(next));
      } catch {
        /* storage unavailable */
      }
      return next;
    });
  }, []);
  return [closed, toggle];
}

/* ------------------------------------------------------------------ */
/* Logo                                                                */
/* ------------------------------------------------------------------ */

/** The sidebar follows the black / white theme, so the symbol takes its text colour. */
function LogoMark({ size = 28 }: { size?: number }) {
  return <span className="text-sb-text"><LogoSymbol size={size} tone="mono" /></span>;
}

/* ------------------------------------------------------------------ */
/* Sidebar                                                             */
/* ------------------------------------------------------------------ */

const iconButton =
  "inline-flex size-11 shrink-0 items-center justify-center rounded-lg text-sb-muted transition-colors hover:bg-sb-hover hover:text-sb-text " +
  "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sb-accent";

export function Sidebar({ mode, onClose }: { mode: "rail" | "drawer"; onClose?: () => void }) {
  const [railCollapsed, toggleCollapsed] = useCollapsed();
  const collapsed = mode === "rail" && railCollapsed;
  // The desktop rail uses compact rows so the whole menu fits a laptop screen;
  // the phone drawer keeps full-size touch targets.
  const compact = mode === "rail";
  const pathname = usePathname();
  const { t } = useT();
  const user = useAuthStore((s) => s.user);
  const openPalette = useAppStore((s) => s.openCommandPalette);
  const { floors, alertCount } = useFloorStatus();
  const pendingCount = usePendingCount();
  // The factories this account is assigned to (a Super Admin reaches all of them).
  const factories = useMemo<FactoryOption[]>(() => {
    if (user?.scope === "Platform") return [{ id: "all", code: "ALL", name: "All factories", detail: "Platform administration" }];
    const list = (user?.factories ?? []).map((f) => ({ id: f.id, code: f.code.slice(0, 3), name: f.name, detail: SCOPE_LABEL[user?.scope ?? ""] ?? "" }));
    return list.length ? list : [{ id: "none", code: "—", name: "No factory", detail: "Ask an administrator" }];
  }, [user]);
  const [factoryId, setFactoryId] = useState<string | null>(null);
  const factory = factories.find((f) => f.id === factoryId) ?? factories[0];
  const searchRef = useRef<HTMLInputElement>(null);
  const navRef = useRef<HTMLElement>(null);
  const [hiddenBelow, setHiddenBelow] = useState(0);
  const [scrolledDown, setScrolledDown] = useState(false);
  const [query, setQuery] = useState("");
  const [hint, setHint] = useState<{ text: string; style: CSSProperties } | null>(null);
  const [closedGroups, toggleGroup] = useClosedGroups();
  // Only the pages this person's role works in (see menuFor); the rest is reachable from the home shortcuts and search.
  const floorById = useMemo(() => new Map(floors.map((f) => [f.id, f])), [floors]);
  const menu = useMemo(
    () => withFloors(menuFor(user, (it) => can(user, ...it.perms)), can(user, P.ProductionView, P.MonitoringView) ? floors.filter((f) => f.isActive) : []),
    [user, floors],
  );

  const onHint: HintHandler = useCallback((text, anchor) => {
    if (!text || !anchor) return setHint(null);
    const r = anchor.getBoundingClientRect();
    setHint({ text, style: { top: r.top + r.height / 2, left: r.right + 10 } });
  }, []);

  useEffect(() => setHint(null), [collapsed, pathname]);

  // The menu is taller than most laptop screens. Track how many items sit
  // below the fold so the "N more" bar can say so, and keep the current
  // page's item in view after every navigation.
  const measureOverflow = useCallback(() => {
    const nav = navRef.current;
    if (!nav) return;
    const bottom = nav.getBoundingClientRect().bottom;
    const below = Array.from(nav.querySelectorAll("a")).filter((a) => a.getBoundingClientRect().bottom > bottom + 1).length;
    setHiddenBelow(below);
    setScrolledDown(nav.scrollTop > 2);
  }, []);

  // Bring the current page's item into view when the page changes or the rail
  // collapses / expands, and only then. This used to run on every resize of
  // the list as well: near the bottom the "N more" row disappears, the list
  // grows, the menu jumped back to the active item, the row came back, and
  // so on, so the menu bounced up and down and its last items couldn't be
  // reached. Only the menu itself scrolls (scrollIntoView would also move the
  // page and the app shell).
  // The menu's shape: it changes when the role's menu or the floors arrive after
  // the first render, and then the current page has to be brought into view again.
  const menuShape = menu.map((g) => `${g.id}:${g.items.length}`).join(",");
  useEffect(() => {
    const nav = navRef.current;
    if (!nav) return;
    const item = nav.querySelector<HTMLElement>('[aria-current="page"]');
    if (item) {
      const box = nav.getBoundingClientRect();
      const r = item.getBoundingClientRect();
      const margin = 8;
      // Leave room at the bottom for the "N more" row, which appears under the
      // list after this and would otherwise cover the item it just scrolled to.
      const bottomMargin = margin + 36;
      if (r.top < box.top + margin) nav.scrollTop -= box.top + margin - r.top;
      else if (r.bottom > box.bottom - bottomMargin) nav.scrollTop += r.bottom - (box.bottom - bottomMargin);
    }
    measureOverflow();
  }, [pathname, collapsed, menuShape, measureOverflow]);

  // Re-count the items below the fold whenever the list changes size or
  // content (permissions arriving, a group opened). Measuring never scrolls.
  useEffect(() => {
    const nav = navRef.current;
    if (!nav) return;
    let frame = 0;
    const remeasure = () => {
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(measureOverflow);
    };
    remeasure();
    const ro = new ResizeObserver(remeasure);
    ro.observe(nav);
    return () => {
      cancelAnimationFrame(frame);
      ro.disconnect();
    };
  }, [user, closedGroups, collapsed, measureOverflow]);

  const scrollMenu = () => {
    const nav = navRef.current;
    if (!nav) return;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    nav.scrollBy({ top: nav.clientHeight * 0.8, behavior: reduced ? "auto" : "smooth" });
  };

  // Ctrl/Cmd+K focuses this search box when it's on screen. Registered in
  // the capture phase so it wins over the palette's own Ctrl+K toggle; when
  // the box is hidden (collapsed rail, phone layout) the palette opens.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!(e.ctrlKey || e.metaKey) || e.key.toLowerCase() !== "k") return;
      const input = searchRef.current;
      if (!input || input.offsetParent === null) return;
      e.preventDefault();
      e.stopImmediatePropagation();
      input.focus();
    };
    window.addEventListener("keydown", onKey, true);
    return () => window.removeEventListener("keydown", onKey, true);
  }, []);

  const isMac = typeof navigator !== "undefined" && /Mac|iPhone|iPad/.test(navigator.platform);
  const statusWord = (floorId: string) => t(`sidebar.status.${floorById.get(floorId)?.status ?? "ok"}`);

  const renderItem = (item: NavItem) => {
    const label = item.label ?? t(item.labelKey);
    const active = isActivePath(pathname, item.href);
    const badgeCount = item.badge === "alerts" ? alertCount : item.badge === "approvals" ? pendingCount : 0;
    const status = item.floorId ? floorById.get(item.floorId)?.status : undefined;
    let ariaLabel: string | undefined;
    if (item.floorId && item.floorCode && status) {
      ariaLabel = t("sidebar.floorAria", { code: item.floorCode, name: label, status: statusWord(item.floorId) });
    } else if (badgeCount > 0) {
      ariaLabel = t("sidebar.countAria", { name: label, n: badgeCount });
    }
    return (
      <SidebarItem
        key={item.id}
        item={item}
        label={label}
        active={active}
        collapsed={collapsed}
        compact={compact}
        ariaLabel={ariaLabel}
        badgeCount={badgeCount}
        status={status}
        statusLabel={item.floorId && status ? statusWord(item.floorId) : undefined}
        demoLabel={t("sidebar.demoTag")}
        testId={navTestId(item)}
        onNavigate={onClose}
        onHint={onHint}
      />
    );
  };

  return (
    <aside
      className={cn(
        appFontVariables,
        "flex h-full shrink-0 flex-col overflow-hidden border-r border-sb-border bg-sb-bg font-plex text-sb-text",
        mode === "drawer" ? "w-full" : collapsed ? "w-[76px]" : "w-[264px]",
        mode === "rail" && "transition-[width] duration-200 ease-out motion-reduce:transition-none",
      )}
      aria-label={mode === "drawer" ? undefined : "Sidebar"}
    >
      {/* Header: logo + wordmark, collapse (rail) or close (drawer). */}
      <div className={cn("flex shrink-0 items-center", compact ? "h-12" : "h-14", collapsed ? "justify-center px-0" : "gap-2 pl-4 pr-2.5")}>
        {collapsed ? (
          <button
            type="button"
            onClick={toggleCollapsed}
            aria-label={t("sidebar.expand")}
            aria-expanded={false}
            onMouseEnter={(e) => onHint(t("sidebar.expand"), e.currentTarget)}
            onMouseLeave={() => onHint(null)}
            onFocus={(e) => onHint(t("sidebar.expand"), e.currentTarget)}
            onBlur={() => onHint(null)}
            className={iconButton}
          >
            <LogoMark />
          </button>
        ) : (
          <>
            <Link
              href="/app"
              onClick={onClose}
              className="flex min-h-11 min-w-0 flex-1 items-center gap-2.5 rounded-lg focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sb-accent"
            >
              <span className="text-sb-text"><Logo height={compact ? 26 : 30} tone="mono" label="BunonBrain" /></span>
            </Link>
            {mode === "drawer" ? (
              <button type="button" onClick={onClose} aria-label={t("sidebar.close")} className={iconButton} data-drawer-close>
                <X size={18} aria-hidden="true" />
              </button>
            ) : (
              <button
                type="button"
                onClick={toggleCollapsed}
                aria-label={t("sidebar.collapse")}
                aria-expanded={true}
                title={t("sidebar.collapse")}
                className={iconButton}
              >
                <PanelLeftClose size={18} aria-hidden="true" />
              </button>
            )}
          </>
        )}
      </div>

      {/* Factory switcher and search. */}
      <div className={cn("shrink-0", compact ? "space-y-1.5 pb-2" : "space-y-2 pb-3")}>
        <FactorySwitcher
          current={factory}
          factories={factories}
          onChange={(f) => setFactoryId(f.id)}
          collapsed={collapsed}
          compact={compact}
          label={t("sidebar.switchFactory")}
          menuLabel={t("sidebar.factories")}
          onHint={onHint}
        />
        <div className={collapsed ? "px-0" : "px-3"} data-tour="search">
          {collapsed ? (
            <button
              type="button"
              onClick={() => openPalette()}
              aria-label={t("sidebar.searchLabel")}
              aria-keyshortcuts="Control+K Meta+K"
              onMouseEnter={(e) => onHint(t("sidebar.search"), e.currentTarget)}
              onMouseLeave={() => onHint(null)}
              onFocus={(e) => onHint(t("sidebar.search"), e.currentTarget)}
              onBlur={() => onHint(null)}
              className={cn(iconButton, "mx-auto flex")}
            >
              <Search size={18} aria-hidden="true" />
            </button>
          ) : (
            <div className="relative">
              <label htmlFor={`sidebar-search-${mode}`} className="sr-only">
                {t("sidebar.searchLabel")}
              </label>
              <Search size={15} aria-hidden="true" className="pointer-events-none absolute left-2.5 top-1/2 -translate-y-1/2 text-sb-muted" />
              <input
                ref={searchRef}
                id={`sidebar-search-${mode}`}
                type="search"
                autoComplete="off"
                placeholder={t("sidebar.search")}
                aria-keyshortcuts="Control+K Meta+K"
                aria-describedby={`sidebar-search-${mode}-hint`}
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                // Enter (or Down) hands the text to the command palette, which
                // searches pages and can send the question to Ask.
                onKeyDown={(e) => {
                  if (e.key === "Enter" || e.key === "ArrowDown") {
                    e.preventDefault();
                    openPalette(query.trim());
                    setQuery("");
                  } else if (e.key === "Escape") {
                    if (query) setQuery("");
                    else e.currentTarget.blur();
                  }
                }}
                className={cn(compact ? "h-9" : "h-11", "w-full rounded-lg border border-sb-border bg-sb-input pl-8 pr-[3.25rem] text-[13px] text-sb-text placeholder:text-sb-label focus:outline-none focus-visible:ring-2 focus-visible:ring-sb-accent [&::-webkit-search-cancel-button]:hidden")}
              />
              <kbd
                id={`sidebar-search-${mode}-hint`}
                className="pointer-events-none absolute right-2 top-1/2 -translate-y-1/2 rounded border border-sb-border px-1 py-0.5 font-plexmono text-[10.5px] leading-none text-sb-label"
              >
                {query ? "Enter" : isMac ? "⌘K" : "Ctrl K"}
              </kbd>
            </div>
          )}
        </div>
      </div>

      {/* Navigation groups; this part scrolls on its own. */}
      <div className="flex min-h-0 flex-1 flex-col">
      <nav
        ref={navRef}
        aria-label="Main"
        onScroll={measureOverflow}
        className={cn(
          "sb-scroll min-h-0 flex-1 overflow-y-auto overflow-x-hidden border-t pb-3",
          scrolledDown ? "border-sb-divider" : "border-transparent",
        )}
      >
        {user?.mustChangePassword && (
          <div className={cn("pt-3", collapsed ? "px-0" : "px-3")} data-testid="sidebar-must-change">
            {collapsed ? (
              <Link href="/app/account?changePassword=1" onClick={onClose} aria-label="Set a new password to unlock your menu" className={cn(iconButton, "mx-auto flex")}>
                <KeyRound size={18} aria-hidden="true" />
              </Link>
            ) : (
              <div className="rounded-lg border border-sb-border bg-sb-input p-3 text-[13px] leading-5">
                <p className="flex items-center gap-2 font-semibold text-sb-text"><KeyRound size={15} aria-hidden="true" /> Menu locked</p>
                <p className="mt-1 text-sb-dim">You&apos;re signed in with a temporary password. Set a new one and your menu opens.</p>
                <Link href="/app/account?changePassword=1" onClick={onClose} className="mt-2 inline-flex h-9 items-center rounded-md bg-sb-accent px-3 font-medium text-sb-ink hover:opacity-90">Set a new password</Link>
              </div>
            )}
          </div>
        )}
        {menu.map((group) => {
          const items = group.items;
          const headingId = `sb-${mode}-${group.id}`;
          // The group holding the current page always stays open.
          const holdsActive = items.some((it) => isActivePath(pathname, it.href));
          const open = collapsed || holdsActive || !closedGroups[group.id];
          return (
            <div key={group.id} className={cn(compact ? "pt-1.5" : "pt-2", collapsed ? "px-0" : "px-3")}>
              {collapsed ? (
                <div aria-hidden="true" className="mx-auto mb-2 h-px w-6 bg-sb-divider" />
              ) : (
                <button
                  type="button"
                  id={headingId}
                  onClick={() => toggleGroup(group.id)}
                  disabled={holdsActive}
                  aria-expanded={open}
                  aria-controls={`${headingId}-list`}
                  className="mb-0.5 flex w-full items-center gap-1.5 rounded-md px-2.5 py-0.5 text-left text-[11.5px] font-semibold leading-5 tracking-[0.02em] text-sb-label transition-colors hover:text-sb-text disabled:cursor-default disabled:hover:text-sb-label focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sb-accent"
                  data-testid={`nav-group-${group.id}`}
                >
                  <span className="flex-1">{t(group.labelKey)}</span>
                  {!open && <span className="normal-case tracking-normal text-sb-muted">{items.length}</span>}
                  <ChevronDown size={13} aria-hidden="true" className={cn("shrink-0 transition-transform", !open && "-rotate-90")} />
                </button>
              )}
              {open && (
                <ul id={`${headingId}-list`} className={compact ? "space-y-px" : "space-y-0.5"} aria-labelledby={collapsed ? undefined : headingId} aria-label={collapsed ? t(group.labelKey) : undefined}>
                  {items.map(renderItem)}
                </ul>
              )}
            </div>
          );
        })}
      </nav>
      {/* "N more" row while items are hidden below the fold. It sits under the
          list (never over it). Mouse and touch convenience only: keyboard
          users reach every item with Tab. */}
      {hiddenBelow > 0 && (
        <button
          type="button"
          tabIndex={-1}
          aria-hidden="true"
          onClick={scrollMenu}
          className={cn(
            "flex h-8 shrink-0 items-center justify-center gap-1.5 border-t border-sb-divider bg-sb-bg font-plexmono text-[11px] uppercase tracking-[0.08em] text-sb-label transition-colors hover:text-sb-text",
          )}
        >
          {!collapsed && t("sidebar.moreBelow", { n: hiddenBelow })}
          <ChevronDown size={14} aria-hidden="true" />
        </button>
      )}
      </div>

      {/* Footer, pinned to the bottom: Settings, Help and Sign out in one row, then the account. */}
      <div className={cn("shrink-0 space-y-1 border-t border-sb-divider", compact ? "py-1.5" : "py-2", collapsed ? "px-0" : "px-3")}>
        <FooterActions
          items={FOOTER_ITEMS.filter((it) => can(user, ...it.perms))}
          pathname={pathname}
          collapsed={collapsed}
          compact={compact}
          onNavigate={onClose}
          onHint={onHint}
        />
        <AccountMenu collapsed={collapsed} compact={compact} factoryName={factory.name} onHint={onHint} />
      </div>

      {/* One shared tooltip for the collapsed rail (fixed, so the scroll area can't clip it). */}
      {collapsed && hint && (
        <div
          role="presentation"
          aria-hidden="true"
          className="pointer-events-none fixed z-[60] -translate-y-1/2 whitespace-nowrap rounded-md border border-sb-border bg-sb-input px-2.5 py-1.5 text-[13px] text-sb-text shadow-[0_8px_24px_rgba(0,0,0,0.4)]"
          style={hint.style}
        >
          {hint.text}
        </div>
      )}
    </aside>
  );
}
