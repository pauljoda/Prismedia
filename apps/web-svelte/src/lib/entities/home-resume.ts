import { goto } from "$app/navigation";
import { navigating, page } from "$app/state";
import { getCapability, hasReadableBookFile } from "$lib/api/capabilities";
import type { EntityCard, EntityCardFull } from "$lib/api/entities";
import { bookReaderHref } from "./book-reader-route";
import { CAPABILITY_KIND, ENTITY_KIND } from "./entity-codes";
import { thumbnailProgress } from "./entity-thumbnail-progress";

/** Separate editions keep their own cursors. Prefer reading unless only listening is underway. */
export function homeBookUsesAudio(item: EntityCard | EntityCardFull, detail?: EntityCardFull | null): boolean {
  if (item.kind !== ENTITY_KIND.book) return false;
  const { progress, separateProgress, listeningProgress } = thumbnailProgress(item);
  if (separateProgress && (!progress || progress >= 1) && listeningProgress && listeningProgress < 1) return true;
  return detail?.id === item.id
    && !!getCapability(detail.capabilities, CAPABILITY_KIND.playableAudio)
    && !hasReadableBookFile(detail.capabilities);
}

/** Capture at route creation only. A history traversal, reload or ordinary detail link has no play intent. */
export function homePlaybackId(): string | null {
  return navigating?.type === "goto" && ["/", "/stats", "/favorites"].includes(navigating.from?.url.pathname ?? "")
    ? page.state.homeResumeId ?? null
    : null;
}

function activityReturn() {
  return (page.url?.pathname === "/stats" || page.url?.pathname === "/favorites") ? page.url.pathname + page.url.search : "/";
}

/** Open the original reader directly. The reader loads its own current, authoritative bookmark. */
export function resumeComicFromHome(id: string, replaceState = false): Promise<void> {
  return goto(`/entities/${encodeURIComponent(id)}/reader?returnTo=${encodeURIComponent(activityReturn())}`, { replaceState });
}

/** Let the book reader resolve both exact PDF/EPUB positions and linked listening checkpoints. */
export function resumeBookFromHome(id: string, replaceState = false): Promise<void> {
  return goto(bookReaderHref({ bookId: id, kind: "book", id, command: "resume", returnTo: activityReturn() }), { replaceState });
}

/** Only explicit resume actions pass an entity-bound play intent to the destination. */
export function resumeFromHome(item: EntityCard, href: string, detail?: EntityCardFull | null): Promise<void> {
  if (item.isWanted) return goto(href);
  switch (item.kind) {
    case ENTITY_KIND.comicInstallment:
      return resumeComicFromHome(item.id);
    case ENTITY_KIND.book:
      if (detail?.id === item.id && hasReadableBookFile(detail.capabilities) && !homeBookUsesAudio(item, detail)) {
        return resumeBookFromHome(item.id);
      }
      break;
    case ENTITY_KIND.comicVolume:
    case ENTITY_KIND.comicSeries:
    case ENTITY_KIND.video:
    case ENTITY_KIND.videoSeries:
    case ENTITY_KIND.videoSeason:
    case ENTITY_KIND.videoEpisode:
    case ENTITY_KIND.movie:
    case ENTITY_KIND.audioTrack:
      break;
    default:
      return goto(href);
  }
  return goto(href, { state: { homeResumeId: item.id } });
}
