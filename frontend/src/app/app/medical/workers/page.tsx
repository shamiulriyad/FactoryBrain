"use client";

// Worker medical profiles: blood group, allergy and chronic-condition flags,
// last visit. Clinical roles only (medical.records.view); every opening of a
// profile is written to the medical access log.

import Link from "next/link";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Badge } from "@/components/ui/Badge";
import { DataTable } from "@/components/analytics/shared";
import { Pagination } from "@/components/access/shared";
import { SearchBox } from "@/components/attendance/shared";
import { Loaded } from "@/components/documents/shared";
import { MED, NoFactory, PrivacyNote, WorkerCell, fmtDay, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { P } from "@/lib/access";
import { medApi, type MedPage, type MedProfileListItem } from "@/lib/medical";

const BASE = `${MED}/workers`;

export default function MedicalWorkersPage() {
  return (
    <RequirePermission perms={[P.MedicalRecordsView]} what="Worker health records">
      <Workers />
    </RequirePermission>
  );
}

function Workers() {
  const s = useMedScope(BASE);
  const list = useResource<MedPage<MedProfileListItem>>(s.ready ? medApi.profilesPath({ factoryId: s.factoryId, q: s.q.get("q"), page: s.q.page, pageSize: 25 }) : null);
  return (
    <div className="page" data-testid="medical-workers">
      <PageHeader eyebrow="Medical centre" title="Worker health records" description="Medical profile, allergies, consent and the history of each worker." actions={s.picker} meta={<PrivacyNote />} />
      {s.noFactory ? <NoFactory /> : (
        <Panel flush>
          <div className="p-3 border-b border-border-subtle">
            <SearchBox value={s.q.get("q")} onChange={(v) => s.q.set({ q: v })} placeholder="Worker name or code" label="Search workers" testId="medw-search" />
          </div>
          <Loaded res={list}>
            {(p) => (
              <>
                <DataTable testId="medw-table" columns={["Worker", "Blood group", "Flags", "Visits", "Last visit"]} empty="No worker matches."
                  rows={p.items.map((x) => [
                    <WorkerCell key="w" worker={x.worker} href={`${BASE}/${x.worker.id}`} />, x.bloodGroup,
                    <span key="f" className="flex gap-1">{x.hasAllergies && <Badge tone="danger">Allergy</Badge>}{x.hasChronicConditions && <Badge tone="warning">Chronic</Badge>}</span>,
                    x.visits, fmtDay(x.lastVisitAt)
                  ])} />
                <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={(n) => s.q.set({ page: String(n) }, false)} />
              </>
            )}
          </Loaded>
        </Panel>
      )}
      <p className="mt-2 text-caption text-fg-tertiary">Open a worker to see or edit their profile. <Link className="hover:underline" href={`${MED}/visits`}>Visits</Link></p>
    </div>
  );
}
