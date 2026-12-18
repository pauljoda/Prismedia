import { getHealth, getDatabaseRestoreHealth } from "$lib/api/generated/prismedia";
import type { HealthResponse, DatabaseRestoreStatusResponse } from "$lib/api/generated/model";
import { DATABASE_BACKUP_STATUS as status } from "$lib/api/generated/codes";
import { unwrapGenerated } from "$lib/api/generated-response";
import { fetchWorkerHealth } from "$lib/api/jobs";
import { fetchDatabaseBackups, type DatabaseBackupList } from "$lib/api/settings";
import { describeWorkerHealth } from "$lib/jobs/worker-health";
import type { LedStatus } from "@prismedia/ui-svelte";

export interface HealthReading {
  label: string;
  detail: string;
  led: LedStatus;
  maintenanceWarning?: string;
  blocksMaintenance?: boolean;
}

const time = new Intl.DateTimeFormat(undefined, { month: "short", day: "numeric", year: "numeric", hour: "numeric", minute: "2-digit" });

function timestamp(value: string | null) {
  if (!value || !Number.isFinite(Date.parse(value))) return "";
  const date = new Date(value);
  return date.toDateString() === new Date().toDateString()
    ? date.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" })
    : time.format(date);
}

/** Report the latest attempt separately from the last usable restore point. */
export function backupReading(list: DatabaseBackupList): HealthReading {
  const ordered = [...list.backups].sort((a, b) => Date.parse(b.createdAt) - Date.parse(a.createdAt));
  const latest = ordered[0];
  const completed = ordered.find(row => row.status === status.completed);
  const when = completed && timestamp(completed.completedAt ?? completed.createdAt);
  const detail = when ? "Last completed " + when : "No completed backup found";
  if (!latest) return { label: "No backups", detail, led: "warning" };
  if (latest.status === status.failed) return { label: "Latest failed", detail, led: "error" };
  if (latest.status === status.running) return { label: "In progress", detail, led: "info" };
  return { label: "Completed", detail, led: "phosphor" };
}

/** Keep raw paths, worker IDs and server error strings out of the UI and copied report. */
export const healthChecks = [
  {
    title: "Server", href: null, required: true,
    async read(signal: AbortSignal): Promise<HealthReading> {
      const data = unwrapGenerated<HealthResponse>(await getHealth({ signal }), "Server unavailable");
      if (!data?.status) throw new Error("Missing server status");
      const version = /^\d+\.\d+\.\d+$/.test(data.version) ? "Prismedia " + data.version : "Prismedia API";
      return { label: "Reachable", detail: version, led: "phosphor" };
    },
  },
  {
    title: "Worker", href: "/jobs",
    async read(signal: AbortSignal): Promise<HealthReading> {
      const worker = await fetchWorkerHealth({ signal });
      const badge = describeWorkerHealth(worker);
      const seen = timestamp(worker.lastSeenAt);
      return { label: badge.status.replace(/^./, c => c.toUpperCase()),
        detail: seen ? "Last heartbeat " + seen : "No heartbeat recorded", led: badge.led,
        maintenanceWarning: badge.led === "error" ? "The worker is offline. Queued work will wait until it reconnects." : undefined };
    },
  },
  {
    title: "Database backups", href: "/settings/database-backups",
    async read(signal: AbortSignal) {
      return backupReading(await fetchDatabaseBackups({ signal }));
    },
  },
  {
    title: "Database restore", href: "/settings/database-backups", required: true,
    async read(signal: AbortSignal): Promise<HealthReading> {
      const restore = unwrapGenerated<DatabaseRestoreStatusResponse>(
        await getDatabaseRestoreHealth({ signal }), "Restore check unavailable",
      );
      if (typeof restore.restorePending !== "boolean" || typeof restore.restoreFailed !== "boolean") {
        throw new Error("Missing restore status");
      }
      if (restore.restoreFailed) return { label: "Failed", detail: "Review the restore in Database Backups", led: "error", blocksMaintenance: true, maintenanceWarning: "Review the failed database restore before queuing work." };
      if (restore.restorePending) return { label: "Pending", detail: "Restore scheduled on restart", led: "warning", blocksMaintenance: true, maintenanceWarning: "Maintenance is paused while a database restore is pending." };
      return { label: "Idle", detail: "No restore pending", led: "idle" };
    },
  },
];

export function supportSummary(readings: HealthReading[], checked: Date) {
  return ["Prismedia server health", checked.toISOString(),
    ...readings.map((row, index) => [healthChecks[index].title, row.label, row.detail].filter(Boolean).join(" · ")),
  ].join("\n");
}
