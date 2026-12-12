"use client";

import { useRouter } from "next/navigation";
import { IdCard, LogOut, UserCircle2 } from "lucide-react";
import { cn } from "@/lib/cn";
import { can, displayName, isDemoSession, logout, useAuthStore } from "@/lib/auth";
import { roleLabel } from "@/lib/access";
import { useT } from "@/lib/useT";
import type { HintHandler } from "./SidebarItem";
import { menuItem, menuPanel, usePopover } from "./usePopover";

/** "rahim.uddin@x.com" → "RU"; "admin@x.com" → "A". */
function initialsOf(email: string): string {
  const local = email.split("@")[0] ?? "";
  const parts = local.split(/[._-]+/).filter(Boolean);
  return ((parts[0]?.[0] ?? "") + (parts[1]?.[0] ?? "")).toUpperCase() || "?";
}

/** Account button pinned to the bottom of the sidebar; its menu has the account pages and sign-out. */
export function AccountMenu({
  collapsed,
  compact = false,
  factoryName,
  onHint,
}: {
  collapsed: boolean;
  compact?: boolean;
  factoryName: string;
  onHint?: HintHandler;
}) {
  const user = useAuthStore((s) => s.user);
  const router = useRouter();
  const { t } = useT();
  const pop = usePopover(collapsed ? "right" : "above");

  if (!user) return null;
  const role = user.roles?.length ? roleLabel(String(user.role)) : "No role";
  const shown = displayName(user);
  const detail = `${role} · ${factoryName}`;
  const name = `${t("sidebar.account")}: ${user.email}, ${role}`;

  async function signOut() {
    pop.close();
    await logout();
    router.replace("/login");
  }

  const signOutLabel = t("auth.signOut");

  return (
    <div className={collapsed ? "flex flex-col items-center gap-0.5" : "flex items-center gap-1"}>
      <div data-testid="session-chip" className={collapsed ? undefined : "min-w-0 flex-1"}>
        <button
          ref={pop.buttonRef}
          type="button"
          aria-haspopup="menu"
          aria-expanded={pop.open}
          aria-label={name}
          onClick={() => {
            onHint?.(null);
            pop.setOpen((o) => !o);
          }}
          onMouseEnter={(e) => collapsed && !pop.open && onHint?.(name, e.currentTarget)}
          onMouseLeave={() => collapsed && onHint?.(null)}
          onFocus={(e) => collapsed && !pop.open && onHint?.(name, e.currentTarget)}
          onBlur={() => collapsed && onHint?.(null)}
          className={cn(
            "flex items-center rounded-lg text-left transition-colors hover:bg-sb-hover",
            "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sb-accent",
            collapsed
              ? cn("mx-auto justify-center", compact ? "size-10" : "size-11")
              : cn("w-full gap-2.5 px-2", compact ? "min-h-10 py-1" : "min-h-11 py-1.5"),
          )}
        >
          <span
            aria-hidden="true"
            className={cn(
              "inline-flex shrink-0 items-center justify-center rounded-full bg-sb-accent font-semibold text-sb-ink",
              compact ? "size-7 text-[11px]" : "size-8 text-[12px]",
            )}
          >
            {initialsOf(user.fullName?.trim() ? user.fullName.replace(/\s+/g, ".") + "@" : user.email)}
          </span>
          <span className={cn("min-w-0 flex-1", collapsed && "sr-only")}>
            <span className="block truncate text-[13px] font-medium leading-5 text-sb-text" title={user.email}>
              {shown}
            </span>
            <span className="block truncate text-[11.5px] leading-4 text-sb-muted" title={detail}>
              <span data-testid="session-role">{role}</span> · {factoryName}
            </span>
          </span>
        </button>

        {pop.open && (
          <div ref={pop.menuRef} role="menu" aria-label={t("sidebar.account")} className={menuPanel} style={pop.style} onKeyDown={pop.onMenuKeyDown}>
            <div className="px-2.5 pb-2 pt-2">
              <p className="truncate text-[13px] font-medium text-sb-text">{shown}</p>
              {shown !== user.email && <p className="truncate text-[12px] text-sb-muted">{user.email}</p>}
              <p className="text-[12px] text-sb-muted">{(user.roles ?? []).map((r) => roleLabel(String(r))).join(", ") || "No role"}</p>
            </div>
            <div className="border-t border-sb-divider pt-1">
              {!isDemoSession(user) && (
                <button type="button" role="menuitem" tabIndex={-1} onClick={() => { pop.close(); router.push("/app/account"); }} className={menuItem} data-testid="menu-account">
                  <UserCircle2 size={16} aria-hidden="true" className="text-sb-muted" />
                  <span>{t("nav.account")}</span>
                </button>
              )}
              {can(user, "self.view") && (
                <button type="button" role="menuitem" tabIndex={-1} onClick={() => { pop.close(); router.push("/app/me"); }} className={menuItem}>
                  <IdCard size={16} aria-hidden="true" className="text-sb-muted" />
                  <span>{t("nav.me")}</span>
                </button>
              )}
            </div>
            <div className="mt-1 border-t border-sb-divider pt-1">
              <button type="button" role="menuitem" tabIndex={-1} onClick={() => void signOut()} className={menuItem}>
                <LogOut size={16} aria-hidden="true" className="text-sb-muted" />
                <span>{t("auth.signOut")}</span>
              </button>
            </div>
          </div>
        )}
      </div>

      {/* Always visible: signing out should never need a menu. */}
      <button
        type="button"
        onClick={() => void signOut()}
        aria-label={signOutLabel}
        title={collapsed ? undefined : signOutLabel}
        data-testid="sign-out"
        onMouseEnter={(e) => collapsed && onHint?.(signOutLabel, e.currentTarget)}
        onMouseLeave={() => collapsed && onHint?.(null)}
        onFocus={(e) => collapsed && onHint?.(signOutLabel, e.currentTarget)}
        onBlur={() => collapsed && onHint?.(null)}
        className={cn(
          "inline-flex shrink-0 items-center justify-center rounded-lg text-sb-muted transition-colors hover:bg-sb-hover hover:text-sb-text",
          "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sb-accent",
          compact ? "size-9" : "size-11",
        )}
      >
        <LogOut size={17} strokeWidth={1.8} aria-hidden="true" />
      </button>
    </div>
  );
}
