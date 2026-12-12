"use client";

import Link from "next/link";
import { cn } from "@/lib/cn";
import { isActivePath, navTestId, type NavItem } from "@/lib/navigation";
import { useT } from "@/lib/useT";
import type { HintHandler } from "./SidebarItem";

/**
 * Settings and Help as one row of two buttons above the account, so the footer
 * takes two rows instead of five and the menu above gets the room. On the
 * collapsed rail they stack as icons. Sign out sits on the account row.
 */
export function FooterActions({
  items,
  pathname,
  collapsed,
  compact,
  onNavigate,
  onHint,
}: {
  items: NavItem[];
  pathname: string;
  collapsed: boolean;
  compact: boolean;
  onNavigate?: () => void;
  onHint?: HintHandler;
}) {
  const { t } = useT();
  if (!items.length) return null;

  const base =
    "flex items-center justify-center rounded-md transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sb-accent";
  const size = collapsed
    ? cn("mx-auto", compact ? "size-10" : "size-11")
    : cn("min-w-0 gap-2 px-2 text-[12.5px] font-medium", compact ? "h-8" : "h-10");

  return (
    <div
      className={collapsed ? "flex flex-col items-center gap-0.5" : "grid gap-1"}
      style={collapsed ? undefined : { gridTemplateColumns: `repeat(${items.length}, minmax(0, 1fr))` }}
    >
      {items.map((item) => {
        const label = t(item.labelKey);
        const active = isActivePath(pathname, item.href);
        const Icon = item.icon;
        return (
          <Link
            key={item.id}
            href={item.href}
            onClick={onNavigate}
            aria-current={active ? "page" : undefined}
            aria-label={collapsed ? label : undefined}
            data-testid={navTestId(item)}
            className={cn(base, size, active ? "bg-sb-active text-sb-text" : "text-sb-dim hover:bg-sb-hover hover:text-sb-text")}
            onMouseEnter={(e) => collapsed && onHint?.(label, e.currentTarget)}
            onMouseLeave={() => collapsed && onHint?.(null)}
            onFocus={(e) => collapsed && onHint?.(label, e.currentTarget)}
            onBlur={() => collapsed && onHint?.(null)}
          >
            {Icon && <Icon size={collapsed ? 18 : 15} strokeWidth={1.8} aria-hidden="true" className={cn("shrink-0", active ? "text-sb-accent" : "text-sb-muted")} />}
            {!collapsed && <span className="truncate">{label}</span>}
          </Link>
        );
      })}
    </div>
  );
}
