import { goto } from "$app/navigation";
import { navigating, page } from "$app/state";
import { resolveEntityHref } from "./entity-codes";

/** A one-shot playback request. Following an ordinary link, going Back or reloading never plays. */
export function playEpisode(id: string, startOver = false, replaceState = false, atSeconds?: number) {
  return openPlayerAt(id, `/videos/${encodeURIComponent(id)}`, startOver, replaceState, atSeconds);
}

/** Open the entity’s own player at a reviewed frame, including movies with a separate detail route. */
export function playVideoMoment(kind: string, id: string, seconds: number) {
  const route = resolveEntityHref(kind, id);
  if (route) return openPlayerAt(id, route, false, false, seconds);
}

function openPlayerAt(id: string, route: string, startOver: boolean, replaceState: boolean, atSeconds?: number) {
  const at = atSeconds !== undefined && Number.isFinite(atSeconds) && atSeconds > 0 ? `?t=${Math.floor(atSeconds)}` : "";
  return goto(route + at, { state: { episodePlay: { id, startOver } }, replaceState });
}

/** Reads a `?t=` start time in whole seconds from a video link; null when absent or invalid. */
export function requestedStartSeconds(url: { searchParams: { get(name: string): string | null } }): number | null {
  const raw = url.searchParams.get("t");
  if (raw === null || !/^\d{1,6}$/.test(raw)) return null;
  const seconds = Number(raw);
  return seconds > 0 ? seconds : null;
}

export function episodePlayIntent() {
  return navigating?.type === "goto" ? page.state.episodePlay : undefined;
}
