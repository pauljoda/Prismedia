import { JOB_RUN_STATUS, type JobRunStatusCode } from "$lib/api/generated/codes";
import type { JobRun } from "$lib/api/generated/model";
import { isEntityKindCode, resolveEntityHref } from "$lib/entities/entity-codes";
import { displayJobHeading, maintenanceJobLogRedacted } from "./helpers";
import { jobRunMoment } from "./job-activity";
import { mapJobRun } from "./jobs-dashboard";
import { catalogJob } from "./run-catalog";

export const runStatusLabels = {
  [JOB_RUN_STATUS.running]: "Running",
  [JOB_RUN_STATUS.queued]: "Queued",
  [JOB_RUN_STATUS.failed]: "Failed",
  [JOB_RUN_STATUS.completed]: "Completed",
  [JOB_RUN_STATUS.cancelled]: "Cancelled",
} satisfies Record<JobRunStatusCode, string>;

export function canCancelRun(run: JobRun) {
  return run.status === JOB_RUN_STATUS.running || run.status === JOB_RUN_STATUS.queued;
}

/** Targets can also be non-entity references. Only navigate to known, independent detail routes. */
export function jobTargetHref(kind: string | null, id: string | null) {
  if (!kind || !id || !isEntityKindCode(kind) || !/^[a-z0-9_-]+$/i.test(id)) return undefined;
  return resolveEntityHref(kind, id);
}

/** Use the same safe fields for the list, details and search. Hidden log text must not affect matching. */
export function presentJobRun(run: JobRun, nsfwMode: string) {
  const view = mapJobRun(run);
  const hidden = maintenanceJobLogRedacted(view, nsfwMode);
  const heading = displayJobHeading(view, nsfwMode);
  const message = hidden ? "Details are hidden." : run.message?.trim() || "";
  const target = hidden ? null : run.targetKind;
  const status = runStatusLabels[run.status];
  return {
    run, heading, message, status,
    label: view.jobLabel,
    description: view.jobDescription,
    progress: view.progress,
    queue: view.queueName,
    target: target && isEntityKindCode(target) ? target : null,
    href: jobTargetHref(target, run.targetId),
    searchable: [heading, message, view.jobLabel, status, run.id].join(" ").toLocaleLowerCase(),
    // The job API creates by type only. Never turn a targeted failure into a library-wide retry.
    rerun: run.status === JOB_RUN_STATUS.failed && !run.targetId && !run.targetKind && !run.targetLabel
      ? catalogJob(run.type)
      : undefined,
  };
}

export type PresentedJobRun = ReturnType<typeof presentJobRun>;

/** Keep live work visible, then list finished runs in reverse chronological order. */
export function matchingJobRuns(rows: PresentedJobRun[], query: string) {
  const terms = query.trim().toLocaleLowerCase().split(/\s+/).filter(Boolean);
  const rank = (run: JobRun) => run.status === JOB_RUN_STATUS.running ? 0 : canCancelRun(run) ? 1 : 2;
  return rows.filter(row => terms.every(term => row.searchable.includes(term))).sort((a, b) =>
    rank(a.run) - rank(b.run) || Date.parse(jobRunMoment(b.run)) - Date.parse(jobRunMoment(a.run)));
}

/** Queued rows show time in queue. A terminal run never grows older in the duration column. */
export function jobRunDuration(run: JobRun, now: number) {
  const start = Date.parse(run.startedAt ?? run.createdAt);
  const end = canCancelRun(run) ? now : Date.parse(run.finishedAt ?? "");
  if (!Number.isFinite(start) || !Number.isFinite(end) || end < start) return "Unavailable";
  const seconds = Math.floor((end - start) / 1000);
  const minutes = Math.floor(seconds / 60);
  if (minutes >= 60) return `${Math.floor(minutes / 60)}h ${minutes % 60}m`;
  return minutes ? `${minutes}m ${seconds % 60}s` : `${seconds}s`;
}
