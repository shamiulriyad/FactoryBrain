"use client";

// Test person tracking and work signals on a recorded video, for floors that
// have no camera yet. See components/monitoring/VideoTest.tsx.

import { RequirePermission } from "@/components/auth/RequireRole";
import { MonitoringTabs } from "@/components/monitoring/shared";
import { VideoTest } from "@/components/monitoring/VideoTest";
import { PageHeader } from "@/components/ui/PageHeader";
import { P } from "@/lib/access";

export default function VideoTestPage() {
  return (
    <RequirePermission perms={[P.MonitoringView]} what="Video test">
      <div className="page" data-testid="video-test-page">
        <PageHeader eyebrow="Central monitoring" title="Video test"
          description="No camera yet? Use a recorded floor video: every person is found and followed, and you see who is working and who shows no work movement." />
        <MonitoringTabs className="mb-5" />
        <VideoTest />
      </div>
    </RequirePermission>
  );
}
