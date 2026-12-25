"use client";

// Judge demo ("Explore Judge Demo"): when the API has JUDGE_DEMO_FACTORY set,
// this page lists that real company's roles; picking one signs the browser in
// as the company's own account for it, with no password (JudgePicker). Without
// a judge demo the page falls back to the interactive demo below.
//
// Interactive demo entry. On an open demo (the default) the page starts a
// reviewer session by itself, so the link goes straight to the role list; when
// the server asks for the shared demo credential (DEMO_REQUIRE_LOGIN=true) it
// shows the sign-in form first. Then pick any of the platform's roles. The list comes from the API (every system
// role has a demo account behind it); choosing one signs the browser in as that
// role's account and opens its normal dashboard. Coming back here switches role
// without signing in again. Only works on a demo deployment (DEMO_MODE=true).
// The roles are shown by team (DemoTeamPicker); the open team is kept in the
// address (?team=…) so the browser's back button returns to the list of teams.

import { Suspense, useCallback, useEffect, useRef, useState, type ReactNode } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { Activity, BookOpen, LogIn, LogOut, RefreshCw } from "lucide-react";
import {
  demoLogin,
  demoSwitchRole,
  fetchDemoInfo,
  fetchDemoSession,
  fetchJudgeInfo,
  judgeStart,
  logout,
  useAuthStore,
  type DemoInfo,
  type DemoSession,
  type JudgeInfo
} from "@/lib/auth";
import { useBusinessStore } from "@/store/business.store";
import { useAppStore } from "@/store/app.store";
import { Button } from "@/components/ui/Button";
import { Input } from "@/components/ui/Input";
import { PasswordInput } from "@/components/ui/PasswordInput";
import { Callout } from "@/components/ui/Callout";
import { AUTH_SCOPE, AuthCard, AuthPage, EMAIL_SHAPE } from "@/components/auth/AuthCard";
import { BrandLogo } from "@/components/v2/BrandMark";
import { DemoStory } from "@/components/demo/DemoStory";
import { DemoTeamPicker } from "@/components/demo/DemoTeamPicker";

/** Only same-app paths are accepted as a destination (no open redirect). */
function safeNext(raw: string | null): string {
  if (!raw || !raw.startsWith("/app") || raw.startsWith("//")) return "/app";
  return raw;
}

function formatTime(iso?: string | null): string {
  if (!iso) return "";
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? "" : d.toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });
}

/** The first visit to /app shows onboarding and a tour; a reviewer should land on the dashboard. */
function skipFirstVisitScreens() {
  useBusinessStore.getState().completeOnboarding();
  useAppStore.getState().setTourDismissed(true);
}

function DemoLogin({ info, onSignedIn }: { info: DemoInfo; onSignedIn: (s: DemoSession) => void }) {
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    if (!EMAIL_SHAPE.test(email.trim())) return setError("Enter the demo email address.");
    if (!password) return setError("Enter the demo password.");
    setSubmitting(true);
    setError(null);
    const r = await demoLogin(email.trim(), password);
    setSubmitting(false);
    if (r.ok) {
      setPassword("");
      onSignedIn(r.session);
      return;
    }
    setError(
      r.reason === "invalid" ? "That is not the demo email and password."
        : r.reason === "preparing" ? "The demo data is being prepared. Try again in a minute."
        : r.reason === "busy" ? "Too many reviewers are using the demo right now. Try again shortly."
        : r.reason === "rate_limited" ? `Too many attempts. Try again in ${r.retryAfterSeconds ?? 60} seconds.`
        : "The demo can't be reached right now. Try again shortly."
    );
  }

  return (
    <AuthCard
      title="Explore the demo"
      subtitle="Sign in once with the demo credentials, then try every role in a sample garment factory."
      notice={
        !info.ready ? (
          <Callout tone="warning" role="status">
            The demo data is being prepared. Sign-in opens in a minute.
          </Callout>
        ) : null
      }
      footer={<Link href="/" className="text-accent font-medium hover:underline underline-offset-2">Back to the website</Link>}
    >
      <form onSubmit={submit} noValidate className="flex flex-col gap-4" data-testid="demo-login-form">
        <label className="flex flex-col">
          <span className="field-label">Demo email</span>
          <Input type="email" autoComplete="username" required value={email} onChange={(e) => setEmail(e.target.value)} />
        </label>
        <label className="flex flex-col">
          <span className="field-label">Demo password</span>
          <PasswordInput autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
        </label>
        {error && (
          <p role="alert" className="rounded-[var(--radius-control)] border border-[var(--risk-high-border)] bg-[var(--risk-high-soft)] px-3 py-2 text-caption text-[var(--risk-high)]">
            {error}
          </p>
        )}
        <Button type="submit" variant="primary" size="lg" disabled={submitting} iconLeft={<LogIn size={14} />}>
          {submitting ? "Signing in…" : "Sign in to the demo"}
        </Button>
        <p className="text-caption text-fg-tertiary">
          {`Your session lasts ${info.sessionHours} hours. Everything is sample data in a separate demo database, shared with other reviewers and restored every day. Signing in here signs this browser out of a real BunonBrain account.`}
        </p>
      </form>
    </AuthCard>
  );
}

/** Open demo: no credential. Starts the session as soon as the page loads (and once more on "Try again"). */
function OpenEntry({ info, onSignedIn, onRetry }: { info: DemoInfo; onSignedIn: (s: DemoSession) => void; onRetry: () => void }) {
  const [error, setError] = useState<string | null>(null);
  const started = useRef(false);

  const enter = useCallback(async () => {
    setError(null);
    const r = await demoLogin("", "");
    if (r.ok) {
      onSignedIn(r.session);
      return;
    }
    setError(
      r.reason === "preparing" ? "The demo data is being prepared. Try again in a minute."
        : r.reason === "busy" ? "Too many people are using the demo right now. Try again shortly."
        : r.reason === "rate_limited" ? `Too many attempts. Try again in ${r.retryAfterSeconds ?? 60} seconds.`
        : "The demo can't be reached right now. Try again shortly."
    );
  }, [onSignedIn]);

  useEffect(() => {
    if (started.current || !info.ready) return;
    started.current = true;
    void enter();
  }, [enter, info.ready]);

  if (!info.ready || error) {
    return (
      <AuthCard
        title="Explore the demo"
        subtitle={error ?? "The demo data is being prepared. It opens in a minute."}
        footer={<Link href="/" className="text-accent font-medium hover:underline underline-offset-2">Back to the website</Link>}
      >
        <Button variant="primary" onClick={() => (info.ready ? void enter() : onRetry())} iconLeft={<RefreshCw size={14} />} data-testid="demo-open-retry">
          Try again
        </Button>
      </AuthCard>
    );
  }
  return (
    <div className="flex min-h-[40dvh] items-center justify-center" role="status" aria-live="polite">
      <p className="text-caption text-fg-tertiary">Opening the demo…</p>
    </div>
  );
}

/** The page's introduction, with the way into the story beside it (below it on a small screen). */
function Intro({ story, children }: { story: boolean; children: ReactNode }) {
  if (!story) return <div className="mt-4 max-w-3xl">{children}</div>;
  return (
    <div className="mt-5 grid items-center gap-x-10 gap-y-6 lg:grid-cols-[minmax(0,0.85fr)_minmax(0,1fr)]">
      <div>{children}</div>
      <DemoStory />
    </div>
  );
}

/** Opens the guide to the demo's data; in the header of both role lists. */
function GuideLink() {
  return (
    <Link href="/explore-demo/guide" data-testid="demo-guide-link" className="inline-flex h-8 items-center gap-1.5 px-2 text-caption text-accent underline-offset-4 hover:underline">
      <BookOpen size={14} aria-hidden /> Demo guide
    </Link>
  );
}

function RolePicker({ session, next, openAccess, onEnded }: { session: DemoSession; next: string; openAccess: boolean; onEnded: () => void }) {
  const router = useRouter();
  const search = useSearchParams();
  const teamId = search?.get("team") ?? null;
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  async function choose(roleId: string) {
    setBusy(roleId);
    setError(null);
    const r = await demoSwitchRole(roleId);
    if (r.ok) {
      skipFirstVisitScreens();
      router.push(next);
      return;
    }
    setBusy(null);
    if (r.reason === "ended") onEnded();
    else setError("That role couldn't be opened. Try again.");
  }

  function openTeam(id: string | null) {
    const params = new URLSearchParams(search?.toString() ?? "");
    if (id) params.set("team", id);
    else params.delete("team");
    const qs = params.toString();
    router.push(qs ? `/explore-demo?${qs}` : "/explore-demo", { scroll: false });
    window.scrollTo({ top: 0, behavior: "smooth" });
  }

  async function signOut() {
    await logout();
    // An open demo would start a new session at once on this page, so leaving goes to the website.
    if (openAccess) router.replace("/");
    else onEnded();
  }

  return (
    <div className={`${AUTH_SCOPE} min-h-[100dvh]`}>
      <header className="border-b border-site-fg/10">
        <div className="mx-auto flex max-w-6xl flex-wrap items-center justify-between gap-3 px-5 py-4">
          <Link href="/" aria-label="BunonBrain home"><BrandLogo height={30} tone="auto" /></Link>
          <div className="flex items-center gap-2">
            <GuideLink />
            <Button variant="secondary" size="sm" onClick={signOut} iconLeft={<LogOut size={14} />} data-testid="demo-sign-out">
              Leave the demo
            </Button>
          </div>
        </div>
      </header>
      <main className="mx-auto max-w-6xl px-5 py-10 sm:py-14">
        <h1 className="text-[2rem] font-light leading-[1.08] tracking-[-0.03em] text-fg-primary sm:text-[2.6rem]">
          {teamId ? "Choose a role" : "Choose a team, then a role"}
        </h1>
        <Intro story={!teamId}>
          <p className="text-[1rem] leading-relaxed text-fg-secondary">
            The sample factory is split into teams. Open a team to see its roles and what each one does, then open a role&apos;s
            dashboard. Come back here any time to switch role. You won&apos;t need to sign in again.
          </p>
          <p className="mt-1 text-caption text-fg-tertiary">
            {`Session ends ${formatTime(session.expiresAt)}`}
            {session.nextResetAt ? ` · Demo data is restored ${formatTime(session.nextResetAt)}` : ""}
          </p>
        </Intro>
        {error && (
          <div className="mt-4">
            <Callout tone="warning" role="alert">{error}</Callout>
          </div>
        )}
        <div className={teamId ? "mt-6" : "mt-8"}>
          <DemoTeamPicker roles={session.roles} teamId={teamId} onTeamChange={openTeam} busyRoleId={busy} onChoose={choose} />
        </div>
      </main>
    </div>
  );
}

/** The role that sees the machine and decides on the repair. */
const LIVE_ROLE = "FactoryManager";

/** Judge demo: the company's roles by team; choosing one opens its dashboard as the company's own account. */
function JudgePicker({ info, next }: { info: JudgeInfo; next: string }) {
  const router = useRouter();
  const search = useSearchParams();
  const teamId = search?.get("team") ?? null;
  const user = useAuthStore((s) => s.user);
  const currentRole = user?.judgeDemo ? String(user.role) : null;
  const roles = info.roles.map((r) => ({ ...r, current: r.roleId === currentRole }));
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  async function open(roleId: string, path: string, key = roleId) {
    setBusy(key);
    setError(null);
    const r = await judgeStart(roleId);
    if (r.ok) {
      skipFirstVisitScreens();
      router.push(path);
      return;
    }
    setBusy(null);
    setError(
      r.reason === "role" ? "That role isn't available any more. Pick another one."
        : r.reason === "rate_limited" ? "Too many sign-ins from this network. Try again in a minute."
        : "The demo can't be reached right now. Try again shortly."
    );
  }

  function openTeam(id: string | null) {
    const params = new URLSearchParams(search?.toString() ?? "");
    if (id) params.set("team", id);
    else params.delete("team");
    const qs = params.toString();
    router.push(qs ? `/explore-demo?${qs}` : "/explore-demo", { scroll: false });
    window.scrollTo({ top: 0, behavior: "smooth" });
  }

  async function leave() {
    if (user) await logout();
    router.replace("/");
  }

  return (
    <div className={`${AUTH_SCOPE} min-h-[100dvh]`}>
      <header className="border-b border-site-fg/10">
        <div className="mx-auto flex max-w-6xl flex-wrap items-center justify-between gap-3 px-5 py-4">
          <Link href="/" aria-label="BunonBrain home"><BrandLogo height={30} tone="auto" /></Link>
          <div className="flex items-center gap-2">
            <GuideLink />
            <Button variant="secondary" size="sm" onClick={leave} iconLeft={<LogOut size={14} />} data-testid="demo-sign-out">
              {user ? "Leave the demo" : "Back to the website"}
            </Button>
          </div>
        </div>
      </header>
      <main className="mx-auto max-w-6xl px-5 py-10 sm:py-14" data-testid="judge-demo">
        <p className="v2-mono flex items-center gap-2 text-[0.62rem] text-accent">
          <span aria-hidden className="size-1.5 bg-[#CFDC5A]" />
          Explore Judge Demo
        </p>
        <div className="mt-4 flex flex-wrap items-center justify-between gap-x-8 gap-y-4">
          <h1 className="text-[2rem] font-light leading-[1.08] tracking-[-0.03em] text-fg-primary sm:text-[2.6rem]">
            {teamId ? `Choose a role at ${info.factoryName}` : `${info.factoryName}: choose a team, then a role`}
          </h1>
          {!teamId && info.roles.some((r) => r.roleId === LIVE_ROLE) && (
            <Button variant="primary" disabled={busy !== null} iconLeft={<Activity size={15} />} data-testid="demo-live-open"
              onClick={() => void open(LIVE_ROLE, "/app/fault-to-repair", "live")}>
              {busy === "live" ? "Opening…" : "Live machine fault"}
            </Button>
          )}
        </div>
        <Intro story={!teamId}>
          <p className="text-[1rem] leading-relaxed text-fg-secondary">
            {`This is ${info.factoryName}'s live workspace, not a copy. Each role opens as one of the company's own staff accounts, with no password, and every feature is on, AI included. Come back here any time to switch role.`}
          </p>
          <p className="mt-1 text-caption text-fg-tertiary">
            {`Changes you make are real and visible to the company. You stay signed in for ${info.sessionHours} hours while you use it.`}
          </p>
          <p className="mt-3 text-caption text-fg-secondary">
            Some pages fill during the working day, so today can look empty.{" "}
            <Link href="/explore-demo/guide" className="text-accent underline underline-offset-4">See how the demo&apos;s data works</Link>
          </p>
        </Intro>
        {error && (
          <div className="mt-4">
            <Callout tone="warning" role="alert">{error}</Callout>
          </div>
        )}
        <div className={teamId ? "mt-6" : "mt-8"}>
          <DemoTeamPicker
            roles={roles}
            teamId={teamId}
            onTeamChange={openTeam}
            busyRoleId={busy}
            onChoose={(roleId) => void open(roleId, next)}
            footnote={`Everything inside is ${info.factoryName}'s own data.`}
          />
        </div>
      </main>
    </div>
  );
}

function ExploreDemo() {
  const search = useSearchParams();
  const next = safeNext(search?.get("next") ?? null);
  const [judge, setJudge] = useState<JudgeInfo | null | undefined>(undefined);
  const [info, setInfo] = useState<DemoInfo | null | undefined>(undefined);
  const [session, setSession] = useState<DemoSession | null | undefined>(undefined);

  const load = useCallback(async () => {
    const j = await fetchJudgeInfo();
    setJudge(j);
    if (j?.enabled) return;
    const i = await fetchDemoInfo();
    setInfo(i);
    setSession(i?.enabled ? await fetchDemoSession() : null);
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  if (judge?.enabled) return <JudgePicker info={judge} next={next} />;

  if (judge === undefined || info === undefined || session === undefined) {
    return (
      <div className={`${AUTH_SCOPE} flex min-h-[100dvh] items-center justify-center`} role="status" aria-live="polite">
        <p className="text-caption text-fg-tertiary">Loading the demo…</p>
      </div>
    );
  }

  if (session) return <RolePicker session={session} next={next} openAccess={info?.openAccess === true} onEnded={() => setSession(null)} />;

  return (
    <AuthPage>
      {info === null ? (
        <AuthCard title="Demo unavailable" subtitle="The demo server can't be reached right now. It may be waking up; try again in a minute.">
          <Button variant="primary" onClick={() => { setJudge(undefined); setInfo(undefined); void load(); }} iconLeft={<RefreshCw size={14} />}>Try again</Button>
        </AuthCard>
      ) : !info.enabled ? (
        <AuthCard title="The demo isn't open right now" subtitle="The interactive demo is switched off at the moment. Please try again later, or ask us for a guided demo.">
          <Link href="/demo" className="text-accent font-medium hover:underline underline-offset-2">Request a guided demo instead</Link>
        </AuthCard>
      ) : info.openAccess ? (
        <OpenEntry info={info} onSignedIn={setSession} onRetry={() => { setJudge(undefined); setInfo(undefined); void load(); }} />
      ) : (
        <DemoLogin info={info} onSignedIn={setSession} />
      )}
    </AuthPage>
  );
}

export default function ExploreDemoPage() {
  return (
    <Suspense fallback={null}>
      <ExploreDemo />
    </Suspense>
  );
}
