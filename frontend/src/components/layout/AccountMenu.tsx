"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { ChevronDown, HelpCircle, IdCard, LogOut, Moon, Settings, Sun, UserCircle2 } from "lucide-react";
import { cn } from "@/lib/cn";
import { can, displayName, isDemoSession, logout, useAuthStore } from "@/lib/auth";
import { roleLabel } from "@/lib/access";
import { useT } from "@/lib/useT";
import { setTheme, useTheme } from "@/lib/useTheme";
import { usePopover } from "@/components/sidebar/usePopover";

/** "rahim.uddin@x.com" → "RU"; "admin@x.com" → "A". */
function initialsOf(email: string): string {
  const local = email.split("@")[0] ?? "";
  const parts = local.split(/[._-]+/).filter(Boolean);
  return ((parts[0]?.[0] ?? "") + (parts[1]?.[0] ?? "")).toUpperCase() || "?";
}

const panel =
  "fixed z-[60] rounded-xl border border-border-subtle bg-[var(--bg-surface)] p-1 text-fg-primary shadow-[0_12px_32px_rgba(0,0,0,0.18)]";
const item =
  "flex h-9 w-full items-center gap-2.5 rounded-md px-2.5 text-left text-[13.5px] text-fg-secondary transition-colors " +
  "hover:bg-surface-2 hover:text-fg-primary focus-visible:outline-none focus-visible:bg-surface-2 focus-visible:text-fg-primary";

/**
 * The signed-in person, at the right of the top bar: avatar, name and role.
 * Its menu holds the account pages, the light/dark switch and sign-out; on phones, where the top bar
 * has no room for them, it also holds Settings and Help.
 */
export function AccountMenu() {
  const user = useAuthStore((s) => s.user);
  const router = useRouter();
  const { t } = useT();
  const pop = usePopover("below");
  const theme = useTheme();

  if (!user) return null;
  const role = user.roles?.length ? roleLabel(String(user.role)) : "No role";
  const shown = displayName(user);
  const factoryName =
    user.scope === "Platform" ? "All factories" : user.factories?.length ? user.factories.map((f) => f.name).join(", ") : "No factory";
  const demo = isDemoSession(user);

  function go(href: string) {
    pop.close();
    router.push(href);
  }

  async function signOut() {
    pop.close();
    await logout();
    router.replace(demo ? "/" : "/login");
  }

  return (
    <div data-testid="session-chip">
      <button
        ref={pop.buttonRef}
        type="button"
        aria-haspopup="menu"
        aria-expanded={pop.open}
        aria-label={`${t("sidebar.account")}: ${user.email}, ${role}`}
        onClick={() => pop.setOpen((o) => !o)}
        className={cn(
          "flex h-10 items-center gap-2 rounded-full border border-transparent pl-1 pr-1 text-left transition-colors lg:pr-2.5",
          "hover:border-border-subtle hover:bg-surface-2 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent",
          pop.open && "border-border-subtle bg-surface-2",
        )}
      >
        <span
          aria-hidden="true"
          className="inline-flex size-8 shrink-0 items-center justify-center rounded-full bg-accent text-[12px] font-semibold text-[var(--avatar-fg)]"
        >
          {initialsOf(user.fullName?.trim() ? user.fullName.replace(/\s+/g, ".") + "@" : user.email)}
        </span>
        <span className="hidden min-w-0 max-w-[11rem] lg:block">
          <span className="block truncate text-[13px] font-medium leading-4 text-fg-primary" title={user.email}>
            {shown}
          </span>
          <span data-testid="session-role" className="block truncate text-[11.5px] leading-4 text-fg-tertiary">
            {role}
          </span>
        </span>
        <ChevronDown size={14} aria-hidden="true" className={cn("hidden text-fg-tertiary transition-transform lg:block", pop.open && "rotate-180")} />
      </button>

      {pop.open && (
        <div ref={pop.menuRef} role="menu" aria-label={t("sidebar.account")} className={panel} style={pop.style} onKeyDown={pop.onMenuKeyDown}>
          <div className="flex items-center gap-2.5 px-2.5 pb-2.5 pt-2">
            <span aria-hidden="true" className="inline-flex size-9 shrink-0 items-center justify-center rounded-full bg-accent text-[12.5px] font-semibold text-[var(--avatar-fg)]">
              {initialsOf(user.fullName?.trim() ? user.fullName.replace(/\s+/g, ".") + "@" : user.email)}
            </span>
            <div className="min-w-0">
              <p className="truncate text-[13.5px] font-semibold">{shown}</p>
              {shown !== user.email && <p className="truncate text-[12px] text-fg-tertiary">{user.email}</p>}
            </div>
          </div>
          <div className="mx-1 mb-1 rounded-lg bg-surface-2 px-2.5 py-2 text-[12px] leading-5">
            <p className="truncate text-fg-secondary">{(user.roles ?? []).map((r) => roleLabel(String(r))).join(", ") || "No role"}</p>
            <p className="truncate text-fg-tertiary" title={factoryName}>{factoryName}</p>
          </div>

          <div className="border-t border-border-subtle pt-1">
            {!demo && (
              <button type="button" role="menuitem" tabIndex={-1} onClick={() => go("/app/account")} className={item} data-testid="menu-account">
                <UserCircle2 size={16} aria-hidden="true" />
                <span>{t("nav.account")}</span>
              </button>
            )}
            {can(user, "self.view") && (
              <button type="button" role="menuitem" tabIndex={-1} onClick={() => go("/app/me")} className={item}>
                <IdCard size={16} aria-hidden="true" />
                <span>{t("nav.me")}</span>
              </button>
            )}
            {/* The top bar shows these as icons from sm up. */}
            <button type="button" role="menuitem" tabIndex={-1} onClick={() => go("/app/settings")} className={cn(item, "sm:hidden")}>
              <Settings size={16} aria-hidden="true" />
              <span>{t("nav.settings")}</span>
            </button>
            <button type="button" role="menuitem" tabIndex={-1} onClick={() => go("/app/help")} className={cn(item, "sm:hidden")}>
              <HelpCircle size={16} aria-hidden="true" />
              <span>{t("nav.help")}</span>
            </button>
            {/* The menu stays open, so the change can be seen and undone. */}
            <button
              type="button"
              role="menuitem"
              tabIndex={-1}
              onClick={() => setTheme(theme === "dark" ? "light" : "dark")}
              className={item}
              data-testid="menu-theme"
            >
              {theme === "dark" ? <Sun size={16} aria-hidden="true" /> : <Moon size={16} aria-hidden="true" />}
              <span>{theme === "dark" ? t("settings.themeLight") : t("settings.themeDark")}</span>
            </button>
          </div>
          <div className="mt-1 border-t border-border-subtle pt-1">
            <button type="button" role="menuitem" tabIndex={-1} onClick={() => void signOut()} className={cn(item, "hover:text-[var(--risk-high)]")}>
              <LogOut size={16} aria-hidden="true" />
              <span>{t("auth.signOut")}</span>
            </button>
          </div>
        </div>
      )}
    </div>
  );
}

/** Settings and Help as icon links in the top bar (sm and up). */
export function TopbarLinks({ pathname }: { pathname: string }) {
  const { t } = useT();
  const links = [
    { id: "settings", href: "/app/settings", label: t("nav.settings"), Icon: Settings },
    { id: "help", href: "/app/help", label: t("nav.help"), Icon: HelpCircle },
  ];
  return (
    <>
      {links.map(({ id, href, label, Icon }) => {
        const active = pathname === href || pathname.startsWith(href + "/");
        return (
          <Link
            key={id}
            href={href}
            data-testid={`nav-${id}`}
            aria-label={label}
            title={label}
            aria-current={active ? "page" : undefined}
            className={cn(
              "hidden size-9 items-center justify-center rounded-[var(--radius-control)] transition-colors sm:inline-flex",
              active ? "bg-surface-2 text-accent" : "text-fg-tertiary hover:bg-surface-2 hover:text-fg-primary",
            )}
          >
            <Icon size={16} aria-hidden="true" />
          </Link>
        );
      })}
    </>
  );
}
