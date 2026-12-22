"use client";

import { useCallback, useEffect, useState, Suspense } from "react";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { Sidebar } from "@/components/sidebar/Sidebar";
import { Topbar } from "@/components/layout/Topbar";
import { CommandPalette } from "@/components/layout/CommandPalette";
import { MobileNav } from "@/components/sidebar/MobileNav";
import { useFloorStatusFeed } from "@/lib/useFloorStatus";
import { ToastProvider } from "@/components/ui/Toast";
import { BrandSymbol } from "@/components/v2/BrandMark";
import { useAppStore } from "@/store/app.store";
import { useBusinessStore } from "@/store/business.store";
import { useMounted } from "@/lib/persist";
import { Tour } from "@/components/tour/Tour";
import { can, isDemoSession, refreshSession, useAuthStore, type SessionUser } from "@/lib/auth";
import { currentNavItem, menuFor, ALL_NAV_ITEMS } from "@/lib/navigation";
import { AccessDenied } from "@/components/auth/RequireRole";
import { useT } from "@/lib/useT";

function Inner({ children }: { children: React.ReactNode }) {
  const router = useRouter();
  const search = useSearchParams();
  const resetRequired = useAppStore((s) => s.resetRequired);
  const applyTheme = useAppStore((s) => s.applyTheme);
  const mounted = useMounted();
  const onboarded = useBusinessStore((s) => s.onboardingComplete);
  const pathname = usePathname();
  const authStatus = useAuthStore((s) => s.status);
  const user = useAuthStore((s) => s.user);
  const endedReason = useAuthStore((s) => s.endedReason);
  const { t } = useT();
  const [navOpen, setNavOpen] = useState(false);
  const closeNav = useCallback(() => setNavOpen(false), []);
  // Keeps the sidebar's alert / approval counts (and later floor status) fresh.
  useFloorStatusFeed();

  // The signed-in app is plain black and white (tokens in globals.css under .app-mono);
  // the class lives on <html> so portals (dialogs, menus) are covered, and goes when the app unmounts.
  useEffect(() => {
    document.documentElement.classList.add("app-mono");
    return () => document.documentElement.classList.remove("app-mono");
  }, []);

  useEffect(() => {
    applyTheme();
  }, [applyTheme]);

  // People sign in to work: there is no welcome screen before the app. The flag is still set
  // (on a new browser or after "Reset") because the guided tour waits for it.
  useEffect(() => {
    if (!mounted) return;
    if (!onboarded) useBusinessStore.getState().completeOnboarding();
    if (resetRequired) {
      useAppStore.setState({ resetRequired: false });
      router.replace("/app");
    }
  }, [router, resetRequired, mounted, onboarded]);

  // Session gate. Every /api call needs a signed-in user (the API enforces
  // it); on first load try the refresh cookie, otherwise go to /login.
  useEffect(() => {
    if (authStatus === "unknown") void refreshSession();
  }, [authStatus]);

  useEffect(() => {
    if (authStatus !== "anonymous") return;
    const next = `${pathname ?? "/app"}${search?.toString() ? `?${search.toString()}` : ""}`;
    const reason = endedReason === "expired" ? "&reason=expired" : "";
    router.replace(`/login?next=${encodeURIComponent(next)}${reason}`);
  }, [authStatus, endedReason, pathname, search, router]);

  // A temporary password must be replaced first (the API refuses everything else).
  const mustChange = !!user?.mustChangePassword;
  useEffect(() => {
    if (authStatus === "authenticated" && mustChange && pathname !== "/app/account")
      router.replace("/app/account?changePassword=1");
  }, [authStatus, mustChange, pathname, router]);

  // People who can't open the overview (e.g. a Worker) start on their own home page.
  const home = homeFor(user);
  useEffect(() => {
    if (authStatus === "authenticated" && !mustChange && pathname === "/app" && home !== "/app") router.replace(home);
  }, [authStatus, mustChange, pathname, home, router]);

  // Demo visitors share one identity per role: pages such as Profile & account don't apply.
  const demoHidden = isDemoSession(user) && !!currentNavItem(pathname)?.hideInDemo;
  useEffect(() => {
    if (authStatus === "authenticated" && demoHidden) router.replace(home);
  }, [authStatus, demoHidden, home, router]);

  if (authStatus !== "authenticated") {
    return (
      <div className="flex h-screen w-screen flex-col items-center justify-center gap-3 bg-canvas" role="status" aria-live="polite">
        <BrandSymbol size={40} tone="onDark" />
        <p className="text-caption text-fg-tertiary">{t("auth.checking")}</p>
      </div>
    );
  }

  return (
    <div className="flex h-[100dvh] w-full overflow-hidden bg-canvas">
      <a
        href="#main"
        className="sr-only focus:not-sr-only focus:fixed focus:left-3 focus:top-3 focus:z-[70] focus:rounded-md focus:bg-[var(--bg-surface)] focus:px-3 focus:py-2 focus:text-body focus:shadow"
      >
        Skip to content
      </a>
      <div className="hidden md:block h-full">
        <Sidebar mode="rail" />
      </div>
      <MobileNav open={navOpen} onClose={closeNav} />
      <div className="flex-1 flex flex-col min-w-0">
        <Topbar onOpenNav={() => setNavOpen(true)} />
        {/* relative: absolutely placed children (e.g. sr-only text) stay inside the scroll area instead of stretching the window. */}
        <main id="main" tabIndex={-1} className="relative flex-1 overflow-y-auto focus:outline-none" data-app-route-key={search?.get("focus") ?? undefined}>
          <PageGate user={user} pathname={pathname}>{children}</PageGate>
        </main>
      </div>
      <CommandPalette />
      <Tour />
    </div>
  );
}

/**
 * The first page the user may open: overview, else their own profile, else the
 * first page of their menu (a Doctor starts on the medical dashboard), else
 * account settings (Help in the demo, which has no account page).
 */
function homeFor(user: SessionUser | null): string {
  const overview = ALL_NAV_ITEMS.find((i) => i.href === "/app");
  if (overview && can(user, ...overview.perms)) return "/app";
  if (can(user, "self.view")) return "/app/me";
  const first = menuFor(user, (it) => can(user, ...it.perms))[0]?.items[0];
  if (first) return first.href;
  return isDemoSession(user) ? "/app/help" : "/app/account";
}

/** Shows Access denied instead of a page whose nav entry the user can't open (deep links included). */
function PageGate({ user, pathname, children }: { user: SessionUser | null; pathname: string | null; children: React.ReactNode }) {
  const item = currentNavItem(pathname);
  if (pathname === "/app" && homeFor(user) !== "/app") return null; // redirecting
  if (item?.hideInDemo && isDemoSession(user)) return null; // redirecting home
  if (item && item.perms.length > 0 && !user?.mustChangePassword && !can(user, ...item.perms))
    return <AccessDenied required={item.perms} />;
  return <>{children}</>;
}

export default function AppLayout({ children }: { children: React.ReactNode }) {
  return (
    <ToastProvider>
      <Suspense fallback={<div className="flex h-screen w-screen bg-canvas" />}>
        <Inner>{children}</Inner>
      </Suspense>
    </ToastProvider>
  );
}
