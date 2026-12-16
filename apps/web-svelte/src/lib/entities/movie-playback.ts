import { isPlayableVideo } from "$lib/api/capabilities";
import { fetchEntity, type EntityCardFull } from "$lib/api/entities";
import { ApiError } from "$lib/api/orval-fetch";
import { ENTITY_KIND } from "./entity-codes";

/** The film normally owns its file. Only use a playable, directly owned video as a fallback. */
export async function moviePlaybackSource(movie: EntityCardFull, signal: AbortSignal): Promise<EntityCardFull | null> {
  if (isPlayableVideo(movie.capabilities)) return movie;
  const videos = (movie.childrenByKind ?? [])
    .filter(group => group.kind === ENTITY_KIND.video)
    .flatMap(group => group.entities)
    .filter(child => child.kind === ENTITY_KIND.video && !child.isWanted
      && child.hasSourceMedia && child.parentEntityId === movie.id);
  const inProgress = videos.find(child => Number(child.resumeSeconds) > 0 && Number(child.progress ?? 0) < 1);
  const candidates = inProgress ? [inProgress, ...videos.filter(child => child.id !== inProgress.id)] : videos;
  for (const child of candidates) {
    signal.throwIfAborted();
    const video = await fetchEntity(child.id, { signal }).catch(error => {
      // A scan may have removed the file since the movie was loaded.
      if (error instanceof ApiError && error.status === 404) return null;
      throw error;
    });
    if (!video) continue;
    if (video.parentEntityId === movie.id && video.kind === ENTITY_KIND.video && isPlayableVideo(video.capabilities)) {
      return video;
    }
  }
  return null;
}
