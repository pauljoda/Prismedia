import type { EntityCapabilityProgressCapability, EntityThumbnail } from "$lib/api/generated/model";
import { ENTITY_KIND } from "$lib/entities/entity-codes";

type Chapter = Pick<EntityThumbnail, "id" | "kind" | "hasSourceMedia" | "isWanted">;
type ReadingProgress = Pick<EntityCapabilityProgressCapability, "currentEntityId" | "completedAt" | "consumedPercent">;

/** Keep the server's volume and chapter order. Placeholders stay in the grid only. */
export function readableChapters<T extends Chapter>(items: T[]): T[] {
  return items.filter((item) =>
    item.kind === ENTITY_KIND.comicInstallment && item.hasSourceMedia && !item.isWanted);
}

/** Resolve a bookmark or the next readable chapter within this detail's scope. */
export function comicReadingAction(
  pageOwnerId: string | null,
  chapters: readonly Pick<EntityThumbnail, "id" | "progress">[],
  progress?: ReadingProgress,
) {
  const first = pageOwnerId ?? chapters[0]?.id;
  if (!first) return null;
  const completed = Boolean(progress?.completedAt);
  const saved = progress?.currentEntityId;
  // A missing or stale parent cursor must not strand a saved chapter inside this volume.
  const current = saved && (pageOwnerId ? saved === pageOwnerId : chapters.some(item => item.id === saved));
  const active = !pageOwnerId && !completed && !current
    ? chapters.find(item => Number(item.progress) > 0 && Number(item.progress) < 1)
    : undefined;
  const resume = completed ? undefined : current ? saved : active?.id;
  const unread = !completed && !pageOwnerId && !resume
    ? chapters.find(item => Number(item.progress ?? 0) < 1)
    : undefined;
  return {
    first,
    target: resume ?? unread?.id ?? first,
    label: completed ? "Re-read" : resume ? "Resume" : "Read",
    reset: completed,
    resuming: Boolean(resume),
    coverage: Math.min(100, Math.max(0, Number(progress?.consumedPercent ?? 0) * 100)),
  };
}
