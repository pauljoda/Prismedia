import { getCapability } from "$lib/api/capabilities";
import { updateEntityConsumption, updateEntityProgress } from "$lib/api/consumption";
import { fetchEntity, type EntityCard } from "$lib/api/entities";
import { CAPABILITY_KIND, CONSUMPTION_MODALITY, ENTITY_KIND } from "$lib/api/generated/codes";
import { setContinueDismissed } from "$lib/api/generated/prismedia";
import { unwrapGenerated } from "$lib/api/generated-response";
import { clearEntityShelfCache } from "$lib/entities/shelf-cache";
import { homeBookUsesAudio } from "$lib/entities/home-resume";
import { formatDayLong, localDayKey } from "./consumption-stats";

/** Use the offset of each instant, including events on the opposite side of a DST change. */
export function calendarDay(instant: Date) {
  return localDayKey(instant, -instant.getTimezoneOffset());
}

export function dayHeading(key: string, now = new Date()) {
  if (calendarDay(now) === key) return "Today";
  const yesterday = new Date(now);
  yesterday.setDate(now.getDate() - 1);
  return calendarDay(yesterday) === key ? "Yesterday" : formatDayLong(key);
}

/** Constrain drill-through to the exact chart column, including grouped days and partial windows. */
export function historyHref(
  window: { from: string; to: string },
  filters: { kind?: string; eventKind?: string },
  span?: { startDate: string; endDate: string },
  offsetMinutes = 0,
) {
  const params = new URLSearchParams({ view: "history" });
  const start = Date.parse(window.from);
  const end = Date.parse(window.to);
  const midnight = (day: string) => Date.parse(day + "T00:00:00Z") - offsetMinutes * 60_000;
  const lower = span ? Math.max(start, midnight(span.startDate)) : start;
  const upper = span ? Math.min(end, midnight(span.endDate) + 86_400_000) : end;
  params.set("from", new Date(lower).toISOString());
  params.set("to", new Date(upper).toISOString());
  if (filters.kind) params.set("kind", filters.kind);
  if (filters.eventKind) params.set("eventKind", filters.eventKind);
  return "/stats?" + params.toString();
}

export async function changeContinueVisibility(item: EntityCard, dismissed: boolean, hideNsfw: boolean) {
  unwrapGenerated<void>(
    await setContinueDismissed(item.id, { dismissed }, { hideNsfw }),
    "Could not update Continue.",
    [204],
  );
  clearEntityShelfCache();
}

const timedKinds = new Set<string>([
  ENTITY_KIND.video, ENTITY_KIND.movie, ENTITY_KIND.videoEpisode, ENTITY_KIND.audioTrack,
]);

/** Preserve the current cursor when marking a title complete, just as its detail page does. */
export async function completeActivity(item: EntityCard, hideNsfw: boolean) {
  if (timedKinds.has(item.kind)) {
    await updateEntityConsumption(item.id, { completed: true });
  } else {
    const detail = await fetchEntity(item.id, { hideNsfw });
    const progress = getCapability(detail.capabilities, CAPABILITY_KIND.progress);
    const listening = progress?.checkpoints?.find(checkpoint => checkpoint.modality === CONSUMPTION_MODALITY.listening);
    if (listening && homeBookUsesAudio(item, detail)) {
      await updateEntityProgress(item.id, {
        modality: CONSUMPTION_MODALITY.listening,
        listening: {
          trackEntityId: listening.positionEntityId,
          markerId: listening.markerId,
          offsetSeconds: Number(listening.offsetSeconds ?? 0),
        },
        completed: true,
      });
    } else if (progress?.currentEntityId && Number(progress.total) > 0) {
      await updateEntityProgress(item.id, {
        currentEntityId: progress.currentEntityId,
        modality: item.kind === ENTITY_KIND.book ? CONSUMPTION_MODALITY.reading : undefined,
        unit: progress.unit,
        index: Number(progress.index),
        total: Number(progress.total),
        location: progress.location,
        mode: progress.mode,
        completed: true,
      });
    } else {
      throw new Error("Open the title to review its saved position before marking it complete.");
    }
  }
  clearEntityShelfCache();
}
