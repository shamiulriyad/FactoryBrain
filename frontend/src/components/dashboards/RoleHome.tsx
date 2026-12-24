"use client";

// The home page: one dashboard per role. Each shows what that role does every
// day (and nothing it can't use), built from the same permissions and factory /
// line scope the API enforces. A person with several roles gets the dashboard of
// their highest-ranked one.

import { useEffect } from "react";
import { Activity, AlertTriangle, BarChart3, Box, Building2, CalendarCheck, CalendarDays, Cctv, ClipboardCheck, ClipboardList, Cpu, FilePlus2, FileStack, FileText, Gauge, IdCard, KeyRound, Layers, MonitorDot, ScanLine, ScrollText, ShieldCheck, Target, Truck, UserCog, UsersRound } from "lucide-react";
import { Badge } from "@/components/ui/Badge";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatCard } from "@/components/ui/StatCard";
import { Actions, Card, Empty, Hero, NoFactory, OverviewGroups, Section, useHome, useOverview, type Action } from "@/components/dashboards/kit";
import { OpenExceptions, PlanToday } from "@/components/dashboards/blocks";
import { P } from "@/lib/access";
import { useResource } from "@/lib/useResource";
import { usePendingCount } from "@/lib/useFloorStatus";
import { refreshPendingApprovals, usePendingApprovals } from "@/services/approvals.api";
import { dhaka } from "@/lib/monitoring";
import { can, useAuthStore } from "@/lib/auth";
import { docsApi, type DocListItem, type Paged } from "@/lib/documents";

const I = 17;

const A = {
  users: { href: "/app/admin/users", icon: <UserCog size={I} />, title: "Users", body: "Create accounts, set roles and factory scope.", perms: [P.UsersView] },
  roles: { href: "/app/admin/roles", icon: <KeyRound size={I} />, title: "Roles & permissions", body: "See what every role may do.", perms: [P.RolesView] },
  factories: { href: "/app/admin/factories", icon: <Building2 size={I} />, title: "Factories & lines", body: "Factories, floors, departments and production lines.", perms: [P.FactoriesManage, P.LinesManage, P.DepartmentsManage] },
  audit: { href: "/app/audit", icon: <ScrollText size={I} />, title: "Audit log", body: "Who changed what, and when.", perms: [P.AuditView] },
  planning: { href: "/app/planning", icon: <Target size={I} />, title: "Planning & targets", body: "Orders, allocations, daily plans and targets.", perms: [P.PlanningView] },
  orders: { href: "/app/planning/orders", icon: <ClipboardList size={I} />, title: "Production orders", body: "Register orders and follow their status.", perms: [P.PlanningView] },
  plans: { href: "/app/planning/plans", icon: <CalendarDays size={I} />, title: "Daily plans", body: "Prepare, approve and publish today's plan.", perms: [P.PlanningView] },
  targets: { href: "/app/planning/targets", icon: <Target size={I} />, title: "Targets", body: "Line, shift and hourly targets with their history.", perms: [P.PlanningView] },
  exceptions: { href: "/app/planning/exceptions", icon: <AlertTriangle size={I} />, title: "Delays & exceptions", body: "Behind-target, capacity and missing-data alerts.", perms: [P.PlanningView] },
  reports: { href: "/app/planning/reports", icon: <FileText size={I} />, title: "Plan vs actual reports", body: "Daily, shift, order and delivery reports.", perms: [P.PlanningView] },
  analytics: { href: "/app/analytics", icon: <BarChart3 size={I} />, title: "Factory analytics", body: "Production, machines, workforce and insights.", perms: [P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.ReportsView] },
  monitoring: { href: "/app/monitoring", icon: <MonitorDot size={I} />, title: "Monitoring room", body: "Live events, alerts and cameras.", perms: [P.MonitoringView, P.DevicesView] },
  alerts: { href: "/app/activity", icon: <AlertTriangle size={I} />, title: "Alerts", body: "Floor alerts to acknowledge or escalate.", perms: [P.MonitoringView, P.ProductionView] },
  floorMap: { href: "/app/floor-map", icon: <Layers size={I} />, title: "Live floor map", body: "Floors and lines at a glance.", perms: [P.MonitoringView, P.ProductionView] },
  floorBoard: { href: "/app/overview", icon: <Gauge size={I} />, title: "Floor board", body: "Line efficiency, decisions and machine health.", perms: [P.ProductionView, P.MonitoringView, P.ReportsView] },
  approvals: { href: "/app/approvals", icon: <ShieldCheck size={I} />, title: "Approvals", body: "Decide recommendations waiting for you.", perms: [P.ApprovalsView] },
  attendance: { href: "/app/attendance", icon: <CalendarCheck size={I} />, title: "Attendance & shifts", body: "Check-ins, shifts, breaks and overtime.", perms: [P.AttendanceView, P.OvertimeView] },
  assignments: { href: "/app/assignments", icon: <UsersRound size={I} />, title: "Workstation assignments", body: "Who works where on each line.", perms: [P.WorkersView] },
  workers: { href: "/app/workers", icon: <IdCard size={I} />, title: "Workers", body: "Directory, profiles, cards and status.", perms: [P.WorkersView] },
  devices: { href: "/app/cameras-devices", icon: <Cctv size={I} />, title: "Cameras & devices", body: "Health, sources, zones and the simulator.", perms: [P.CamerasView, P.DevicesView] },
  sensors: { href: "/app/sensors", icon: <Cpu size={I} />, title: "Sensors", body: "Telemetry, RFID and machine readings.", perms: [P.DevicesView, P.MonitoringView] },
  setup: { href: "/app/planning/setup", icon: <Activity size={I} />, title: "Planning setup", body: "Output counters and capacity assumptions per line.", perms: [P.PlanningSetup] },
} satisfies Record<string, Action>;

type Home = ReturnType<typeof useHome>;

/** Shown in a tile whose request failed and that has no earlier answer to show. */
const failed = (r: { data: unknown; error: unknown }) => (r.error && !r.data ? "Unable to load" : null);

/** Super Admin and Factory Admin: the whole system's state and its administration. */
function AdminHome({ home, platform }: { home: Home; platform: boolean }) {
  const overview = useOverview(home.factoryId);
  const users = useResource<{ total: number }>("/api/users?pageSize=1");
  const factories = useResource<unknown[]>(platform ? "/api/factories" : null);
  // The shared count is 0 before the first answer and after a failed one, so it is shown only once the queue has loaded.
  const approvals = usePendingApprovals();
  const canApprovals = useAuthStore((s) => can(s.user, P.ApprovalsView));
  // The shared feed may only ask again in half a minute (it starts before the sign-in is restored on a reload).
  useEffect(() => { if (canApprovals) void refreshPendingApprovals(); }, [canApprovals]);
  const approvalsFailed = !!approvals.error && approvals.pendingCount === 0;
  // Today's plan with its charts stands in for the production figures when the role can see planning.
  const planning = useAuthStore((s) => can(s.user, P.PlanningView));
  return (
    <>
      <Hero home={home} subtitle={platform ? "Every factory on the platform: people, access and how each plant is running." : "Your factory's people, access and how it is running."} />
      <Section title="System" testId="home-admin-counts">
        <div className="grid gap-3 grid-cols-2 xl:grid-cols-4">
          <StatCard label="Users" value={users.data ? users.data.total : "…"} error={failed(users)} hint="accounts you can manage" href="/app/admin/users" testId="home-users" />
          {platform && <StatCard label="Factories" value={factories.data ? factories.data.length : "…"} error={failed(factories)} hint="on the platform" href="/app/admin/factories" testId="home-factories" />}
          <StatCard label="Waiting for approval" value={approvals.loaded ? approvals.pendingCount : "…"} error={approvalsFailed ? "Unable to load" : null} hint="recommendations" href="/app/approvals" testId="home-approvals" />
        </div>
      </Section>
      {home.factoryId && planning && <PlanToday factoryId={home.factoryId} />}
      {home.factoryId && <Section title="Factory now" hint={home.factory?.name}><OverviewGroups overview={overview} ids={planning ? ["workforce", "machines", "alerts"] : ["production", "workforce", "machines", "alerts"]} testId="home-kpis" /></Section>}
      <Actions items={[A.users, A.roles, A.factories, A.audit, A.planning, A.analytics, A.reports, A.monitoring]} title="Administer" />
    </>
  );
}

/** Factory Manager: today's plan against output, deadlines, delays, people and machines. */
function ManagerHome({ home }: { home: Home }) {
  const overview = useOverview(home.factoryId);
  const pending = usePendingCount();
  return (
    <>
      <Hero home={home} subtitle="Today's plan against what the lines have counted, what is late, and who and what is available." />
      <PlanToday factoryId={home.factoryId} />
      <OpenExceptions factoryId={home.factoryId} />
      <Section title="People and machines" hint={home.factory?.name}><OverviewGroups overview={overview} ids={["workforce", "overtime", "machines", "alerts"]} testId="home-kpis" /></Section>
      {pending > 0 && <Section title="Decisions"><StatCard label="Waiting for approval" value={pending} href="/app/approvals" hint="open the queue" testId="home-approvals" /></Section>}
      <Actions items={[A.plans, A.orders, A.targets, A.approvals, A.attendance, A.reports, A.setup, A.analytics]} />
    </>
  );
}

/** Production Supervisor: only their own lines. */
function SupervisorHome({ home }: { home: Home }) {
  const overview = useOverview(home.factoryId);
  const lineIds = useAuthStore((s) => s.user?.lineIds ?? []);
  return (
    <>
      <Hero home={home} subtitle={lineIds.length ? `Your lines: ${lineIds.join(", ")}. Target, output and what needs a look.` : "Target, output and what needs a look on your lines."} />
      <PlanToday factoryId={home.factoryId} />
      <OpenExceptions factoryId={home.factoryId} />
      <Section title="Your lines now"><OverviewGroups overview={overview} ids={["workforce", "machines", "production"]} testId="home-kpis" /></Section>
      <Actions items={[A.targets, A.exceptions, A.assignments, A.attendance, A.alerts, A.floorBoard]} />
    </>
  );
}

/** Monitoring Operator: what is happening now and what is raised. */
function OperatorHome({ home }: { home: Home }) {
  const overview = useOverview(home.factoryId);
  return (
    <>
      <Hero home={home} subtitle="What is running, what is raised, and today's published plan." />
      <Section title="Right now"><OverviewGroups overview={overview} ids={["alerts", "machines"]} testId="home-kpis" /></Section>
      <PlanToday factoryId={home.factoryId} compact />
      <Actions items={[A.monitoring, A.alerts, A.floorMap, A.devices, A.floorBoard, A.analytics]} />
    </>
  );
}

/** HR / Attendance Officer. */
function HrHome({ home }: { home: Home }) {
  const overview = useOverview(home.factoryId);
  return (
    <>
      <Hero home={home} subtitle="Who is in today, who is late or absent, and overtime waiting for a decision." />
      <Section title="Attendance and overtime" hint={home.factory?.name}><OverviewGroups overview={overview} ids={["workforce", "overtime"]} testId="home-kpis" /></Section>
      <Actions items={[A.attendance, A.workers, A.assignments, A.analytics]} />
    </>
  );
}

/** IT / Device Administrator: device health and the data sources feeding the system. */
function DeviceHome({ home }: { home: Home }) {
  const overview = useOverview(home.factoryId);
  const coverage = overview.data?.coverage ?? [];
  return (
    <>
      <Hero home={home} subtitle="Which devices are online, what is reporting, and where data is missing." />
      <Section title="Devices and machines"><OverviewGroups overview={overview} ids={["machines", "alerts"]} testId="home-kpis" /></Section>
      <Section title="Data sources" hint="When each source last delivered data" testId="home-coverage">
        <Card>
          {failed(overview) ? <Empty>Unable to load the data sources.</Empty> : !overview.data ? <div className="p-4"><Skeleton className="h-16" /></div> : coverage.length === 0 ? <Empty>No data sources reported.</Empty> : (
            <table className="w-full text-caption">
              <thead><tr className="text-left text-fg-tertiary"><th className="px-4 py-2 font-medium">Source</th><th className="px-3 py-2 font-medium text-right">Records</th><th className="px-3 py-2 font-medium">Last record</th><th className="px-4 py-2 font-medium">Status</th></tr></thead>
              <tbody>{coverage.map((c) => (
                <tr key={c.source} className="border-t border-border-subtle">
                  <td className="px-4 py-2 font-medium text-fg-primary">{c.label}</td><td className="px-3 py-2 text-right tabular-nums">{c.records.toLocaleString("en-US")}</td>
                  <td className="px-3 py-2">{c.lastRecordAt ? dhaka(c.lastRecordAt) : "never"}</td>
                  <td className="px-4 py-2"><Badge tone={c.availability === "OK" ? "success" : c.availability === "PARTIAL" ? "warning" : "neutral"}>{c.availability === "OK" ? "Reporting" : c.availability === "PARTIAL" ? "Partial" : "No data"}</Badge></td>
                </tr>))}</tbody>
            </table>
          )}
        </Card>
      </Section>
      <Actions items={[A.devices, A.sensors, A.monitoring, A.analytics]} />
    </>
  );
}

/** Management Viewer (owner, director, GM): the whole factory, read-only. */
function ViewerHome({ home }: { home: Home }) {
  const overview = useOverview(home.factoryId);
  return (
    <>
      <Hero home={home} subtitle="The whole factory at a glance: today's plan against output, delays, people, machines and quality. Read-only." />
      <PlanToday factoryId={home.factoryId} />
      <OpenExceptions factoryId={home.factoryId} />
      <Section title="Factory now" hint={home.factory?.name}><OverviewGroups overview={overview} ids={["production", "workforce", "overtime", "machines", "alerts"]} testId="home-kpis" /></Section>
      <Actions items={[A.analytics, A.reports, A.plans, A.monitoring, A.attendance, A.workers, A.approvals, A.floorBoard]} />
    </>
  );
}

/** IE / Planning Officer: styles and SMV, targets, allocations and the daily plans the manager approves. */
function PlanningHome({ home }: { home: Home }) {
  return (
    <>
      <Hero home={home} subtitle="Styles and SMV, line targets, allocations and daily plans. You prepare them; the Factory Manager approves and publishes." />
      <PlanToday factoryId={home.factoryId} />
      <OpenExceptions factoryId={home.factoryId} />
      <Actions items={[
        A.plans, A.orders, A.targets,
        { href: "/app/planning/styles", icon: <ClipboardList size={I} />, title: "Styles & operation bulletins", body: "SMV per operation, machine types and sequence.", perms: [P.PlanningView] },
        { href: "/app/production", icon: <Gauge size={I} />, title: "Time studies & line balancing", body: "Cycle times, bottlenecks and balancing proposals.", perms: [P.ProductionView] },
        A.exceptions, A.reports, A.setup,
      ]} />
    </>
  );
}

/** What each documentation role works on, for the dashboard's subtitle. */
const DOC_ROLE_SUBTITLE: Record<string, string> = {
  DocumentController: "Every department's documents: what is waiting, missing or overdue, and what to verify or archive.",
  Merchandiser: "Buyer orders and their documents: PO, order sheet, BOM, costing and buyer instructions.",
  StoreOfficer: "Store documents and stock: GRN, requisitions, issue notes and balances.",
  QcOfficer: "Inspections and quality documents: defects, rework, AQL and CAPA.",
  ComplianceOfficer: "Compliance audits, safety inspections and training records.",
  CommercialOfficer: "Commercial invoices, packing lists and shipment documents.",
  AccountsOfficer: "Supplier bills matched with the PO and goods received, payment vouchers and salary sheets checked against the payroll input.",
  ProcurementOfficer: "Supplier purchase orders, fabric / trims bookings and proforma invoices, followed up against goods received.",
  SecurityOfficer: "The gate: goods checked against their approved gate pass, and the visitor register.",
  MaintenanceOfficer: "Machine breakdowns and their causes, preventive maintenance due dates, spare parts requisitions and the downtime register.",
};

/** The documentation roles (Document Controller, Merchandiser, Store, QC, Compliance, Commercial). */
function DocsHome({ home }: { home: Home }) {
  const f = home.factoryId;
  const action = useResource<Paged<DocListItem>>(f ? docsApi.list({ factoryId: f, view: "action", pageSize: 1 }) : null);
  const mine = useResource<Paged<DocListItem>>(f ? docsApi.list({ factoryId: f, view: "mine", pageSize: 1 }) : null);
  const q = `?factory=${f}`;
  const docs: Action[] = [
    { href: `/app/documents${q}`, icon: <FileStack size={I} />, title: "Documents", body: "Your departments' documents and what is waiting for you.", perms: [P.DocumentsView] },
    { href: `/app/documents/new${q}`, icon: <FilePlus2 size={I} />, title: "New document", body: "Generate from records, fill a form or upload a file.", perms: [P.DocumentsCreate] },
    { href: `/app/documents/monitor${q}`, icon: <ClipboardList size={I} />, title: "Status board", body: "Missing, pending and overdue documents.", perms: [P.DocumentsMonitor] },
    { href: "/app/merchandising", icon: <Truck size={I} />, title: "Buyer orders", body: "Orders, milestones and their documents.", perms: [P.MerchandisingView] },
    { href: "/app/inventory", icon: <Box size={I} />, title: "Store & stock", body: "Items, balances, rolls and the ledger.", perms: [P.InventoryView] },
    { href: "/app/qc", icon: <ClipboardCheck size={I} />, title: "Quality inspections", body: "Inspections, defects and DHU.", perms: [P.QcView] },
    { href: "/app/vision", icon: <ScanLine size={I} />, title: "Defect detection", body: "Check garment photos for defects.", perms: [P.QcView] },
    { href: "/app/workers", icon: <IdCard size={I} />, title: "Workers", body: "Directory for training and audit records.", perms: [P.WorkersView] },
  ];
  return (
    <>
      <Hero home={home} subtitle={DOC_ROLE_SUBTITLE[String(home.user?.role ?? "")] ?? "Your documents and what is waiting for you."} />
      {can(home.user, P.DocumentsView) && (
        <Section title="Documents" hint={home.factory?.name} testId="home-docs">
          <div className="grid gap-3 grid-cols-2 xl:grid-cols-4">
            <StatCard label="Waiting for you" value={action.data ? action.data.total : "…"} error={failed(action)} hint="reviews, your drafts and corrections" href={`/app/documents/list${q}&view=action`} testId="home-docs-action" />
            <StatCard label="My documents" value={mine.data ? mine.data.total : "…"} error={failed(mine)} hint="prepared or submitted by you" href={`/app/documents/list${q}&view=mine`} testId="home-docs-mine" />
          </div>
        </Section>
      )}
      <Actions items={docs} />
    </>
  );
}

/** A role with permissions but no dedicated dashboard: the pages it can open. */
function GenericHome({ home }: { home: Home }) {
  return (
    <>
      <Hero home={home} subtitle="The pages your role can open." />
      <Actions items={[A.planning, A.analytics, A.monitoring, A.attendance, A.workers, A.devices]} />
    </>
  );
}

export default function RoleHome() {
  const home = useHome();
  const role = String(home.user?.role ?? "");
  const dashboard = role === "SuperAdmin" ? "admin-platform" : role === "FactoryAdmin" ? "admin" : role === "FactoryManager" ? "manager" : role === "ProductionSupervisor" ? "supervisor"
    : role === "MonitoringOperator" ? "operator" : role === "HrOfficer" ? "hr" : role === "DeviceAdmin" ? "device"
    : role === "ManagementViewer" ? "viewer" : role === "PlanningOfficer" ? "planning"
    : role in DOC_ROLE_SUBTITLE ? "documents" : "generic";
  return (
    <div className="page" data-testid="role-home" data-dashboard={dashboard}>
      {!home.factoryId && home.factories !== null && dashboard !== "generic" ? <><Hero home={home} subtitle="" /><NoFactory home={home} /></>
        : home.factories === null ? <NoFactory home={home} />
        : dashboard === "admin-platform" ? <AdminHome home={home} platform />
        : dashboard === "admin" ? <AdminHome home={home} platform={false} />
        : dashboard === "manager" ? <ManagerHome home={home} />
        : dashboard === "supervisor" ? <SupervisorHome home={home} />
        : dashboard === "operator" ? <OperatorHome home={home} />
        : dashboard === "hr" ? <HrHome home={home} />
        : dashboard === "device" ? <DeviceHome home={home} />
        : dashboard === "documents" ? <DocsHome home={home} />
        : dashboard === "viewer" ? <ViewerHome home={home} />
        : dashboard === "planning" ? <PlanningHome home={home} />
        : <GenericHome home={home} />}
    </div>
  );
}
