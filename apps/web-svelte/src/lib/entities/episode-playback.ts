import { ENTITY_KIND } from "./entity-codes";
import type { EntityThumbnail } from "$lib/api/entities";
import type { EntityCapabilityProgressCapability } from "$lib/api/generated/model";
import { numberValue, formatDuration } from "$lib/utils/format";
import { sharedSourceEpisodeDisplayTitle } from "./entity-shared-source-episodes";

export function episodeAvailable(item: EntityThumbnail): boolean {
  return item.kind === ENTITY_KIND.videoEpisode && !item.isWanted && item.hasSourceMedia !== false;
}

export function episodeSeconds(item: EntityThumbnail): number {
  if (Number(item.progress) >= 1) return 0;
  return Math.max(0, numberValue(item.resumeSeconds) ?? (Number(item.progress) * Number(item.durationSeconds ?? 0) || 0));
}

/** The server already advances a completed episode to its successor. Never advance it twice. */
export function episodeDestination(
  ordered: EntityThumbnail[],
  progress?: EntityCapabilityProgressCapability | null,
) {
  const playable = ordered.filter(episodeAvailable);
  const first = playable[0];
  if (!first) return null;
  const cursor = ordered.findIndex(item => item.id === progress?.currentEntityId);
  const after = cursor >= 0 ? ordered.slice(cursor) : [];
  const unfinished = (item: EntityThumbnail) => episodeAvailable(item) && Number(item.progress ?? 0) < 1;
  const target = progress?.completedAt ? first : after.find(unfinished)
    ?? playable.find(item => episodeSeconds(item) > 0)
    ?? playable.find(unfinished) ?? first;
  const replay = Boolean(progress?.completedAt) || Number(target.progress) >= 1;
  const seconds = replay ? 0 : episodeSeconds(target);
  const label = replay ? "Play again" : seconds > 0 ? "Resume" : cursor >= 0 && target.id !== first.id ? "Play next" : "Play";
  return { target, first, seconds, label, replay };
}

export function episodeCode(season: number | null, episode: number | null): string {
  const part = (prefix: string, n: number | null) => n == null ? "" : prefix + String(n).padStart(2, "0");
  return part("S", season) + part("E", episode);
}

export function episodeLabel(item: EntityThumbnail, season: number | null, seconds: number): string {
  const code = episodeCode(season, numberValue(item.sortOrder));
  const title = sharedSourceEpisodeDisplayTitle(item);
  return [code && !title.toUpperCase().includes(code) ? code : null, title, seconds ? formatDuration(seconds) : null]
    .filter(Boolean).join(" · ");
}
