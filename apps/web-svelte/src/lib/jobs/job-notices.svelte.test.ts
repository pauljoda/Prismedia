import { describe, expect, it } from "vitest";
import { JOB_RUN_STATUS as status, JOB_TYPE as type } from "$lib/api/generated/codes";
import type { JobRun } from "$lib/api/generated/model";
import { JobNotices } from "./job-notices.svelte";

const run: JobRun = {
  id: "a", type: type.scanBook, status: status.running, progress: 40,
  createdAt: "2026-01-01T00:00:00Z", startedAt: null, finishedAt: null,
  targetId: null, targetKind: null, targetLabel: null, message: null,
};
const snapshot = (...items: JobRun[]) => ({ items, counts: [] });

describe("job notifications", () => {
  it("keeps history quiet and doesn't announce routine work or repeat a read event", () => {
    const notices = new JobNotices(() => true);
    const routine = { ...run, id: "b", type: type.generatePreview };
    const history = { ...run, id: "c", status: status.failed };
    notices.observe(snapshot(history, run, routine), true);
    expect(notices.unreadCount).toBe(0);
    const next = snapshot(history, { ...run, status: status.completed }, { ...routine, status: status.completed });
    notices.observe(next, true);
    expect(notices.following).toBe(false);
    expect(notices.unreadCount).toBe(1);
    expect(notices.isUnread(run.id)).toBe(true);
    notices.markRead(run.id);
    notices.observe(next, true);
    expect(notices.unreadCount).toBe(0);
    expect(notices.recent).toHaveLength(2);
  });

  it("retains failures through an outage, but never across visibility changes", () => {
    let hide = false;
    const notices = new JobNotices(() => hide);
    const failure = snapshot({ ...run, status: status.failed, targetLabel: "Private" });
    notices.observe(snapshot(run), false);
    notices.observe(failure, false);
    notices.reportFailure(false);
    expect(notices.unavailable).toBe(true);
    expect(notices.unreadCount).toBe(1);
    hide = true;
    notices.reset();
    notices.observe(failure, false);
    expect(notices.unreadCount).toBe(0);
    expect(notices.recent).toEqual([]);
    expect(notices.unavailable).toBe(false);
  });
});
