"use client";

// The demo's role list, grouped by the team each role works in. First a card per
// team (a photo, what the team does, the roles in it); opening a team lists its
// roles with what each one does. A search finds any role directly. The roles
// themselves come from the API; a role this file doesn't know yet appears under
// "Other roles", so a new role is never hidden.

import Image from "next/image";
import { useMemo, useState } from "react";
import {
  ArrowLeft,
  ArrowRight,
  BadgeCheck,
  BarChart3,
  Boxes,
  Briefcase,
  Building2,
  CalendarRange,
  Cctv,
  ClipboardList,
  Cpu,
  Crown,
  Factory,
  FileText,
  HandHeart,
  HardHat,
  HeartPulse,
  Hospital,
  LayoutGrid,
  Package,
  Pill,
  RefreshCw,
  Scale,
  Search,
  ShieldCheck,
  ShieldPlus,
  Ship,
  ShoppingBag,
  ShoppingCart,
  Stethoscope,
  Syringe,
  Ambulance,
  Users,
  Wallet,
  Wrench,
  X,
  type LucideIcon
} from "lucide-react";
import type { DemoRole } from "@/lib/auth";

type Icon = LucideIcon;

export type DemoTeam = {
  id: string;
  title: string;
  tagline: string;
  description: string;
  photo?: string;
  /** Which part of the photo to keep when the wide banner crops it (CSS object-position). */
  focus?: string;
  icon: Icon;
  /** The team's colour for icons and labels: strong enough for small text on light surfaces… */
  color: string;
  /** …and on dark ones. */
  colorDark: string;
  roleIds: string[];
};

export const DEMO_TEAMS: DemoTeam[] = [
  {
    id: "management",
    title: "Management & administration",
    tagline: "Run the factory and the platform",
    description: "Set up factories, users and access, follow every department's figures and take the final decisions.",
    photo: "/site/demo-teams/leadership.jpg",
    icon: Building2,
    color: "#1d4ed8",
    colorDark: "#93c5fd",
    roleIds: ["SuperAdmin", "FactoryAdmin", "FactoryManager", "ManagementViewer"]
  },
  {
    id: "production",
    title: "Production & quality",
    tagline: "Lines, plans, quality and machines",
    description: "Plan orders onto sewing lines, record hourly output, inspect quality and keep the machines running.",
    photo: "/site/demo-teams/production.jpg",
    focus: "50% 40%",
    icon: Factory,
    color: "#047857",
    colorDark: "#6ee7b7",
    roleIds: ["ProductionSupervisor", "PlanningOfficer", "QcOfficer", "MaintenanceOfficer"]
  },
  {
    id: "people",
    title: "People & compliance",
    tagline: "Workers, attendance and audits",
    description: "Manage workers, attendance, leave and overtime, keep the factory ready for buyer audits, and see what a worker sees.",
    photo: "/site/demo-teams/people.jpg",
    focus: "50% 35%",
    icon: Users,
    color: "#b45309",
    colorDark: "#fcd34d",
    roleIds: ["HrOfficer", "ComplianceOfficer", "Worker"]
  },
  {
    id: "supply",
    title: "Orders, stores & finance",
    tagline: "From buyer order to shipment",
    description: "Handle buyer orders, purchasing, store stock, shipping papers, payments and the factory's controlled documents.",
    photo: "/site/demo-teams/supply.jpg",
    icon: Boxes,
    color: "#6d28d9",
    colorDark: "#c4b5fd",
    roleIds: ["Merchandiser", "CommercialOfficer", "ProcurementOfficer", "StoreOfficer", "AccountsOfficer", "DocumentController"]
  },
  {
    id: "security",
    title: "Security & monitoring",
    tagline: "Cameras, alerts, gates and devices",
    description: "Watch cameras and alerts from the monitoring room, control the gates, and look after cameras and devices.",
    photo: "/site/demo-teams/security.jpg",
    icon: Cctv,
    color: "#0f766e",
    colorDark: "#5eead4",
    roleIds: ["MonitoringOperator", "SecurityOfficer", "DeviceAdmin"]
  },
  {
    id: "healthcare",
    title: "Healthcare",
    tagline: "The factory's medical centre",
    description: "Run the medical centre: doctor and nurse visits, medicines, check-ups, worker welfare, workplace safety and hospital referrals.",
    photo: "/site/demo-teams/healthcare.jpg",
    focus: "50% 20%",
    icon: Stethoscope,
    color: "#be123c",
    colorDark: "#fda4af",
    roleIds: [
      "MedicalAdmin",
      "Doctor",
      "Nurse",
      "MedicalOfficer",
      "MedicalStoreOfficer",
      "WelfareOfficer",
      "HealthSafetyOfficer",
      "ExternalReferralCoordinator"
    ]
  }
];

const OTHER_TEAM: DemoTeam = {
  id: "other",
  title: "Other roles",
  tagline: "More roles in the platform",
  description: "Roles that don't belong to one of the teams above.",
  icon: LayoutGrid,
  color: "#475569",
  colorDark: "#cbd5e1",
  roleIds: []
};

const ROLE_ICON: Record<string, Icon> = {
  SuperAdmin: Crown,
  FactoryAdmin: Building2,
  FactoryManager: Briefcase,
  ManagementViewer: BarChart3,
  ProductionSupervisor: ClipboardList,
  PlanningOfficer: CalendarRange,
  QcOfficer: BadgeCheck,
  MaintenanceOfficer: Wrench,
  HrOfficer: Users,
  ComplianceOfficer: Scale,
  Worker: HardHat,
  Merchandiser: ShoppingBag,
  CommercialOfficer: Ship,
  ProcurementOfficer: ShoppingCart,
  StoreOfficer: Package,
  AccountsOfficer: Wallet,
  DocumentController: FileText,
  MonitoringOperator: Cctv,
  SecurityOfficer: ShieldCheck,
  DeviceAdmin: Cpu,
  MedicalAdmin: Hospital,
  Doctor: Stethoscope,
  Nurse: Syringe,
  MedicalOfficer: HeartPulse,
  MedicalStoreOfficer: Pill,
  WelfareOfficer: HandHeart,
  HealthSafetyOfficer: ShieldPlus,
  ExternalReferralCoordinator: Ambulance
};

const SCOPE_LABEL: Record<string, string> = {
  Platform: "Every factory",
  Factory: "Whole factory",
  Line: "Assigned lines",
  Self: "Own records"
};

type TeamWithRoles = DemoTeam & { roles: DemoRole[] };

/** The API's roles placed in their teams, in each team's order; unknown roles go to "Other roles". */
export function groupRoles(roles: DemoRole[]): TeamWithRoles[] {
  const byId = new Map(roles.map((r) => [r.roleId, r]));
  const placed = new Set<string>();
  const teams: TeamWithRoles[] = DEMO_TEAMS.map((team) => {
    const list = team.roleIds.flatMap((id) => {
      const role = byId.get(id);
      if (!role) return [];
      placed.add(id);
      return [role];
    });
    return { ...team, roles: list };
  }).filter((t) => t.roles.length > 0);
  const rest = roles.filter((r) => !placed.has(r.roleId));
  if (rest.length) teams.push({ ...OTHER_TEAM, roles: rest });
  return teams;
}

function TeamPhoto({ team, sizes, priority }: { team: DemoTeam; sizes: string; priority?: boolean }) {
  if (!team.photo) {
    return <div aria-hidden className="absolute inset-0" style={{ background: `linear-gradient(135deg, ${team.color}, #0f172a)` }} />;
  }
  return (
    <Image
      src={team.photo}
      alt=""
      fill
      sizes={sizes}
      priority={priority}
      style={{ objectPosition: team.focus ?? "50% 40%" }}
      className="object-cover motion-safe:transition-transform motion-safe:duration-500 motion-safe:group-hover:scale-[1.04]"
    />
  );
}

function TeamCard({ team, onOpen, priority }: { team: TeamWithRoles; onOpen: () => void; priority: boolean }) {
  const TeamIcon = team.icon;
  const current = team.roles.find((r) => r.current);
  return (
    <button
      type="button"
      onClick={onOpen}
      data-testid={`demo-team-${team.id}`}
      className="group flex h-full w-full flex-col overflow-hidden rounded-2xl border border-border-subtle bg-[var(--bg-surface)] text-left shadow-[0_1px_2px_rgba(15,23,42,0.06)] transition-[box-shadow,border-color,transform] hover:border-border-strong hover:shadow-[0_18px_40px_-18px_rgba(15,23,42,0.35)] motion-safe:hover:-translate-y-0.5 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--accent)]"
    >
      <div className="relative aspect-[16/10] w-full overflow-hidden bg-surface-2">
        <TeamPhoto team={team} sizes="(min-width: 1024px) 384px, (min-width: 640px) 50vw, 100vw" priority={priority} />
        <div aria-hidden className="absolute inset-0 bg-gradient-to-t from-black/80 via-black/25 to-transparent" />
        <span className="absolute left-3 top-3 inline-flex items-center gap-1.5 rounded-full bg-white/95 px-2.5 py-1 text-[12px] font-semibold text-slate-900 shadow-sm">
          <TeamIcon size={14} aria-hidden style={{ color: team.color }} />
          {`${team.roles.length} ${team.roles.length === 1 ? "role" : "roles"}`}
        </span>
        <span className="absolute inset-x-0 bottom-0 flex flex-col gap-0.5 p-4">
          <span className="text-[20px] font-semibold leading-tight tracking-tight text-white">{team.title}</span>
          <span className="text-[13px] text-white/85">{team.tagline}</span>
        </span>
      </div>
      <div className="flex flex-1 flex-col gap-3 p-4">
        <p className="text-body text-fg-secondary">{team.description}</p>
        <ul className="flex flex-wrap gap-1.5" aria-label={`Roles in ${team.title}`}>
          {team.roles.map((r) => (
            <li
              key={r.roleId}
              className={`rounded-full border px-2 py-0.5 text-[11.5px] ${
                r.current ? "border-[var(--accent)] text-fg-primary" : "border-border-subtle text-fg-secondary"
              }`}
            >
              {r.name}
            </li>
          ))}
        </ul>
        <span className="mt-auto flex items-center justify-between gap-2 pt-1 text-caption font-semibold">
          <span className="text-fg-tertiary font-normal">{current ? `You're in as ${current.name}` : ""}</span>
          <span className="inline-flex items-center gap-1 text-accent">
            See the roles
            <ArrowRight size={14} aria-hidden className="motion-safe:transition-transform motion-safe:group-hover:translate-x-0.5" />
          </span>
        </span>
      </div>
    </button>
  );
}

function RoleCard({
  role,
  team,
  showTeam,
  busy,
  disabled,
  onChoose
}: {
  role: DemoRole;
  team: DemoTeam;
  showTeam: boolean;
  busy: boolean;
  disabled: boolean;
  onChoose: () => void;
}) {
  const RoleIcon = ROLE_ICON[role.roleId] ?? team.icon;
  return (
    <button
      type="button"
      onClick={onChoose}
      disabled={disabled}
      data-testid={`demo-role-${role.roleId}`}
      aria-current={role.current ? "true" : undefined}
      style={{ "--team": team.color, "--team-dark": team.colorDark } as React.CSSProperties}
      className={`group flex h-full w-full flex-col gap-3 rounded-2xl border p-4 text-left transition-[box-shadow,border-color,background-color] disabled:opacity-60 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--accent)] ${
        role.current
          ? "border-[var(--accent)] bg-surface-2"
          : "border-border-subtle bg-[var(--bg-surface)] hover:border-border-strong hover:shadow-[0_14px_32px_-18px_rgba(15,23,42,0.35)]"
      }`}
    >
      <span className="flex items-start gap-3">
        <span
          aria-hidden
          className="flex size-11 shrink-0 items-center justify-center rounded-xl text-[var(--team)] dark:text-[var(--team-dark)]"
          style={{ backgroundColor: `${team.color}1a` }}
        >
          <RoleIcon size={22} aria-hidden />
        </span>
        <span className="flex min-w-0 flex-1 flex-col gap-1">
          <span className="text-[15px] font-semibold leading-snug text-fg-primary">{role.name}</span>
          <span className="flex flex-wrap gap-1.5">
            <span className="rounded-full border border-border-subtle px-2 py-0.5 text-[11px] text-fg-secondary">
              {role.current ? "Current role" : SCOPE_LABEL[role.scope] ?? role.scope}
            </span>
            {showTeam && (
              <span
                className="rounded-full px-2 py-0.5 text-[11px] font-medium text-[var(--team)] dark:text-[var(--team-dark)]"
                style={{ backgroundColor: `${team.color}1f` }}
              >
                {team.title}
              </span>
            )}
          </span>
        </span>
      </span>
      <span className="text-caption text-fg-secondary line-clamp-4">{role.description}</span>
      <span className="mt-auto flex items-center justify-between gap-2 border-t border-border-subtle pt-3 text-caption">
        <span className="truncate text-fg-tertiary">{`Signs in as ${role.identityName}`}</span>
        <span className="inline-flex shrink-0 items-center gap-1 font-semibold text-accent">
          {busy ? (
            <>
              Opening
              <RefreshCw size={14} className="animate-spin" aria-hidden />
            </>
          ) : (
            <>
              Open dashboard
              <ArrowRight size={14} aria-hidden className="motion-safe:transition-transform motion-safe:group-hover:translate-x-0.5" />
            </>
          )}
        </span>
      </span>
    </button>
  );
}

function matches(role: DemoRole, team: DemoTeam, q: string): boolean {
  const text = `${role.name} ${role.description} ${team.title} ${role.roleId}`.toLowerCase();
  return q
    .toLowerCase()
    .split(/\s+/)
    .filter(Boolean)
    .every((word) => text.includes(word));
}

export function DemoTeamPicker({
  roles,
  teamId,
  onTeamChange,
  busyRoleId,
  onChoose,
  footnote = "Everything inside the demo is sample data."
}: {
  roles: DemoRole[];
  /** The open team, or null for the list of teams. */
  teamId: string | null;
  onTeamChange: (teamId: string | null) => void;
  busyRoleId: string | null;
  onChoose: (roleId: string) => void;
  /** The line under the teams, after the photo credit. */
  footnote?: string;
}) {
  const teams = useMemo(() => groupRoles(roles), [roles]);
  const [query, setQuery] = useState("");
  const q = query.trim();
  const open = teamId ? teams.find((t) => t.id === teamId) ?? null : null;

  const found = useMemo(
    () => (q ? teams.flatMap((team) => team.roles.filter((r) => matches(r, team, q)).map((role) => ({ role, team }))) : []),
    [teams, q]
  );

  const search = (
    <label className="relative flex w-full items-center sm:w-80">
      <span className="sr-only">Search the roles</span>
      <Search size={16} aria-hidden className="pointer-events-none absolute left-3 text-fg-tertiary" />
      <input
        type="search"
        value={query}
        onChange={(e) => setQuery(e.target.value)}
        placeholder={`Search all ${roles.length} roles, e.g. nurse`}
        data-testid="demo-role-search"
        className="h-10 w-full rounded-full border [&::-webkit-search-cancel-button]:hidden border-border-subtle bg-[var(--bg-surface)] pl-9 pr-9 text-body text-fg-primary placeholder:text-fg-tertiary focus:border-[var(--accent)] focus:outline-none focus:ring-2 focus:ring-[var(--accent-soft)]"
      />
      {query && (
        <button type="button" onClick={() => setQuery("")} aria-label="Clear the search" className="absolute right-2 rounded-full p-1 text-fg-tertiary hover:text-fg-primary">
          <X size={14} aria-hidden />
        </button>
      )}
    </label>
  );

  const roleGrid = (items: { role: DemoRole; team: DemoTeam }[], showTeam: boolean) => (
    <ul className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3" data-testid="demo-roles">
      {items.map(({ role, team }) => (
        <li key={role.roleId}>
          <RoleCard
            role={role}
            team={team}
            showTeam={showTeam}
            busy={busyRoleId === role.roleId}
            disabled={busyRoleId !== null}
            onChoose={() => onChoose(role.roleId)}
          />
        </li>
      ))}
    </ul>
  );

  if (q) {
    return (
      <section aria-label="Search results" className="flex flex-col gap-5">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <p className="text-body text-fg-secondary" role="status">
            {found.length === 0
              ? `No role matches “${q}”.`
              : `${found.length} ${found.length === 1 ? "role matches" : "roles match"} “${q}”`}
          </p>
          {search}
        </div>
        {found.length > 0 && roleGrid(found, true)}
      </section>
    );
  }

  if (open) {
    const TeamIcon = open.icon;
    return (
      <section aria-labelledby="demo-team-title" className="flex flex-col gap-5">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <button
            type="button"
            onClick={() => onTeamChange(null)}
            data-testid="demo-back-to-teams"
            className="inline-flex items-center gap-1.5 rounded-full border border-border-subtle bg-[var(--bg-surface)] px-3 py-1.5 text-caption font-semibold text-fg-primary hover:border-border-strong"
          >
            <ArrowLeft size={14} aria-hidden />
            All teams
          </button>
          {search}
        </div>
        {/* On a phone the photo fills the banner behind the text. From tablet width the text has a dark panel
            on the left and the photo the rest, so a wide banner doesn't crop the photo to a thin strip. */}
        <div className="relative h-52 overflow-hidden rounded-2xl border border-border-subtle bg-[#0b1324] sm:h-64 md:h-72">
          <div className="absolute inset-0 md:left-[42%]">
            <TeamPhoto team={open} sizes="(min-width: 1152px) 660px, (min-width: 768px) 58vw, 100vw" priority />
            <div
              aria-hidden
              className="absolute inset-0 bg-gradient-to-r from-black/85 via-black/55 to-black/10 md:from-[#0b1324] md:via-[#0b1324]/25 md:via-35% md:to-transparent"
            />
          </div>
          <div className="absolute inset-0 flex flex-col justify-end gap-2 p-5 sm:p-7 md:w-[48%] md:justify-center">
            <span className="inline-flex w-fit items-center gap-1.5 rounded-full bg-white/95 px-2.5 py-1 text-[12px] font-semibold text-slate-900">
              <TeamIcon size={14} aria-hidden style={{ color: open.color }} />
              {`${open.roles.length} ${open.roles.length === 1 ? "role" : "roles"}`}
            </span>
            <h2 id="demo-team-title" className="text-[26px] font-semibold leading-tight tracking-tight text-white sm:text-[30px]">
              {open.title}
            </h2>
            <p className="text-[14px] leading-relaxed text-white/90">{open.description}</p>
          </div>
        </div>
        <p className="text-caption text-fg-tertiary">Pick a role to open its dashboard, with exactly the access that role has.</p>
        {roleGrid(open.roles.map((role) => ({ role, team: open })), false)}
      </section>
    );
  }

  return (
    <section aria-label="Teams" className="flex flex-col gap-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-body text-fg-secondary">{`${teams.length} teams · ${roles.length} roles`}</p>
        {search}
      </div>
      <ul className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3" data-testid="demo-teams">
        {teams.map((team, i) => (
          <li key={team.id}>
            <TeamCard team={team} onOpen={() => onTeamChange(team.id)} priority={i < 3} />
          </li>
        ))}
      </ul>
      <p className="text-[11px] text-fg-tertiary">{`Team photos: Pexels. ${footnote}`}</p>
    </section>
  );
}
