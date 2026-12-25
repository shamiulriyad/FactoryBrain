"use client";

import { Suspense } from "react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { FaultToRepair } from "@/components/monitoring/FaultToRepair";
import { P } from "@/lib/access";

export default function FaultToRepairPage() {
  return (
    <RequirePermission perms={[P.MonitoringView]} what="Fault to repair">
      <Suspense fallback={null}>
        <FaultToRepair />
      </Suspense>
    </RequirePermission>
  );
}
