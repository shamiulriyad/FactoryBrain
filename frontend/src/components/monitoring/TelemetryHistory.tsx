"use client";

// A machine's telemetry per day, for any period up to a year. Raw messages are
// kept for the retention period; after that the day's average, lowest and
// highest readings remain, so old days are still here.

import { useState } from "react";
import { CalendarRange } from "lucide-react";
import { HistoryRange } from "@/components/history/HistoryRange";
import { Panel } from "@/components/ui/Panel";
import { SkeletonRows } from "@/components/ui/Status";
import { useResource } from "@/lib/useResource";
import { errorMessage } from "@/lib/api";
import { formatDate } from "@/lib/format";
import { dhakaToday, qs } from "@/lib/monitoring";
import { num, type TelemetryDays, type TelemetryStat } from "@/lib/iot";

function Stat({ s, digits, unit }: { s?: TelemetryStat | null; digits: number; unit: string }) {
  if (!s) return <span className="text-fg-tertiary">—</span>;
  return (
    <>
      {num(s.average, digits, unit)}
      <span className="block text-[11px] text-fg-tertiary">{num(s.min, digits)} – {num(s.max, digits)}</span>
    </>
  );
}

export function TelemetryHistory({ machineId, source }: { machineId: string; source: string }) {
  const today = dhakaToday();
  const [range, setRange] = useState(() => {
    const d = new Date(`${today}T00:00:00Z`);
    d.setUTCDate(d.getUTCDate() - 29);
    return { from: d.toISOString().slice(0, 10), to: today };
  });
  const res = useResource<TelemetryDays>(`/api/iot/machines/${encodeURIComponent(machineId)}/telemetry/daily${qs({ ...range, source })}`);
  const days = res.data ? [...res.data.days].reverse() : [];
  return (
    <Panel className="xl:col-span-2" title="Telemetry by day" icon={<CalendarRange size={15} />} testId="machine-telemetry-days"
      subtitle={`Average, with lowest and highest below${res.data ? ` · raw messages are kept ${res.data.rawRetentionDays} days, these figures stay` : ""}`}>
      <div className="p-3 border-b border-border-subtle"><HistoryRange from={range.from} to={range.to} onChange={setRange} allowAll={false} testId="telemetry-range" /></div>
      {res.error && !res.data ? <p className="p-4 text-caption text-fg-tertiary">{errorMessage(res.error)}</p> : !res.data ? <div className="p-4"><SkeletonRows rows={4} /></div>
        : days.length === 0 ? <p className="p-4 text-caption text-fg-tertiary">No telemetry in these days.</p> : (
          <div className="overflow-auto max-h-[28rem]">
            <table className="w-full text-caption">
              <thead><tr className="text-left text-fg-tertiary"><th className="px-4 py-2">Day</th><th>Messages</th><th>Errors</th><th>Power</th><th>Current</th><th>Temperature</th><th>Vibration</th></tr></thead>
              <tbody>{days.map((d) => (
                <tr key={d.day} className="border-t border-border-subtle align-top tabular-nums">
                  <td className="px-4 py-1.5 whitespace-nowrap">{formatDate(d.day)}{d.summarised && <span className="block text-[11px] text-fg-tertiary">daily summary</span>}</td>
                  <td>{d.messages}</td>
                  <td>{d.errorMessages}</td>
                  <td><Stat s={d.powerWatts} digits={0} unit=" W" /></td>
                  <td><Stat s={d.currentAmps} digits={2} unit=" A" /></td>
                  <td><Stat s={d.temperatureC} digits={1} unit=" °C" /></td>
                  <td><Stat s={d.vibrationMmS} digits={1} unit=" mm/s" /></td>
                </tr>
              ))}</tbody>
            </table>
          </div>
        )}
    </Panel>
  );
}
