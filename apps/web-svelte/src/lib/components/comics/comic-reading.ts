import type { EntityCapabilityProgressCapability, EntityThumbnail } from "$lib/api/generated/model";
import { ENTITY_KIND } from "$lib/entities/entity-codes";

type Chapter = Pick<EntityThumbnail, "id" | "kind" | "hasSourceMedia" | "isWanted">;
type ReadingProgress = Pick<EntityCapabilityProgressCapability, "currentEntityId" | "completedAt" | "consumedPercent">;

/** Keep the server's volume and chapter order. Placeholders stay in the grid only. */
export function readableChapters<T extends Chapter>(items: T[]): T[] {
  return items.filter((item) =>
    item.kind === ENTITY_KIND.comicInstallment && item.hasSourceMedia && !item.isWanted);
}

/** Both buttons must open the same readable chapter, scoped to the detail being viewed. */
export function comicReadingAction(
  pageOwnerId: string | null,
  chapters: readonly Pick<Chapter, "id">[],
  progress?: ReadingProgress,
) {
  const first = pageOwnerId ?? chapters[0]?.id;
  if (!first) return null;
  const completed = Boolean(progress?.completedAt);
  const saved = progress?.currentEntityId;
  const resume = !completed && saved && (pageOwnerId ? saved === pageOwnerId : chapters.some(item => item.id === saved));
  return {
    first,
    target: resume ? saved : first,
    label: completed ? "Re-read" : resume ? "Resume" : "Read",
    reset: completed,
    resuming: Boolean(resume),
    coverage: Math.min(100, Math.max(0, Number(progress?.consumedPercent ?? 0) * 100)),
  };
}
