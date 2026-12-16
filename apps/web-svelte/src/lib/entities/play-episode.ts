import { goto } from "$app/navigation";
import { navigating, page } from "$app/state";

/** A one-shot playback request. Following an ordinary link, going Back or reloading never plays. */
export function playEpisode(id: string, startOver = false, replaceState = false) {
  return goto(`/videos/${encodeURIComponent(id)}`, { state: { episodePlay: { id, startOver } }, replaceState });
}

export function episodePlayIntent() {
  return navigating?.type === "goto" ? page.state.episodePlay : undefined;
}
