import { JOB_RUN_STATUS, JOB_TYPE, type JobTypeCode } from "$lib/api/generated/codes";
import type { JobListResponse, JobRun } from "$lib/api/generated/model";
import { createOptionalContext } from "$lib/utils/context";
import { jobRunMoment } from "./job-activity";
import { RUN_CATALOG } from "./run-catalog";

const visibleCompletions = new Set<JobTypeCode>([
  ...RUN_CATALOG.flatMap(group => group.entries.map(item => item.jobType)),
  JOB_TYPE.acquisitionImport, JOB_TYPE.databaseBackup, JOB_TYPE.bulkIdentify,
  JOB_TYPE.integrationTransfer, JOB_TYPE.acquireSubtitle, JOB_TYPE.acquireSubtitles,
]);

function active(run: JobRun) {
  return run.status === JOB_RUN_STATUS.running || run.status === JOB_RUN_STATUS.queued;
}

/** In-memory feed scoped to the authenticated layout and the current visibility mode. */
export class JobNotices {
  private previous = new Set<string>();
  private unread = $state.raw<ReadonlySet<string>>(new Set());
  recent = $state.raw<JobRun[]>([]);
  following = $state(false);
  loaded = $state(false);
  unavailable = $state(false);

  constructor(private readonly hideNsfw: () => boolean) {}

  get unreadCount() { return this.unread.size; }
  isUnread(id: string) { return this.unread.has(id); }

  /** Reading a notification never clears the corresponding server failure. */
  markRead(id?: string) {
    const next = new Set(this.unread);
    if (id) next.delete(id);
    else next.clear();
    this.unread = next;
  }

  reset() {
    this.previous.clear();
    this.recent = [];
    this.markRead();
    this.unavailable = false;
    this.loaded = false;
    this.following = false;
  }

  reportFailure(hideNsfw: boolean) {
    if (this.hideNsfw() === hideNsfw) this.unavailable = true;
  }

  /** Only transitions from known live runs create an unread indicator. A page of
   * older results entering the bounded server response must not cause alerts. */
  observe(response: JobListResponse, hideNsfw: boolean) {
    if (this.hideNsfw() !== hideNsfw) return;
    const live = response.items.filter(active);
    const events = response.items.filter(run =>
      run.status === JOB_RUN_STATUS.failed ||
      (run.status === JOB_RUN_STATUS.completed && visibleCompletions.has(run.type))
    ).sort((a, b) => Date.parse(jobRunMoment(b)) - Date.parse(jobRunMoment(a)));
    const unread = new Set(events.filter(run => this.previous.has(run.id) || this.unread.has(run.id)).map(run => run.id));
    this.recent = events;
    this.unread = unread;
    this.previous = new Set(live.map(run => run.id));
    this.following = live.length > 0;
    this.unavailable = false;
    this.loaded = true;
  }
}

const notices = createOptionalContext<JobNotices | null>("Job notices", null);
export const jobNotices = notices.use;
export const provideJobNotices = notices.provide;
