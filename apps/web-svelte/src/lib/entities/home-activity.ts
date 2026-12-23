import { fetchEntity, fetchEntityThumbnails, type EntityCard, type EntityCardFull } from "$lib/api/entities";
import { getCapability, getImagesCapability } from "$lib/api/capabilities";
import { CAPABILITY_KIND, ENTITY_DATE_TYPE, ENTITY_FILE_ROLE, ENTITY_KIND } from "$lib/api/generated/codes";
import { singleFileBookProgressDisplay } from "./book-entity-reader";
import { homeBookUsesAudio } from "./home-resume";
import { thumbnailProgress } from "./entity-thumbnail-progress";

export interface HomeActivity {
  item: EntityCard;
  href: string;
}

export const featuredLimit = 3;

function isChapter(item: EntityCard) {
  return item.kind === ENTITY_KIND.comicInstallment || item.kind === ENTITY_KIND.bookChapter || item.kind === ENTITY_KIND.videoEpisode;
}

function isReadingItem(item: EntityCard) {
  return item.kind === ENTITY_KIND.book || item.kind === ENTITY_KIND.comicInstallment
    || item.kind === ENTITY_KIND.comicVolume || item.kind === ENTITY_KIND.comicSeries;
}

/** What Home knows about its featured entries beyond their cards. */
export interface ActivityContext {
  details: Map<string, EntityCardFull>;
  parents: Map<string, EntityCard>;
}

let remembered: { key: string; context: ActivityContext } | undefined;
const contextKey = (entries: HomeActivity[], hideNsfw: boolean) => [hideNsfw, ...entries.map(entry => entry.item.id)].join();

/** The context last fetched for exactly these entries, so returning to Home draws it whole at once. */
export function rememberedContext(entries: HomeActivity[], hideNsfw: boolean): ActivityContext | undefined {
  return remembered?.key === contextKey(entries, hideNsfw) ? remembered.context : undefined;
}

/** Retrieve visible context only. Failure to enrich an item must never prevent opening it. */
export async function activityContext(entries: HomeActivity[], hideNsfw: boolean, signal: AbortSignal): Promise<ActivityContext> {
  const options = { hideNsfw, signal };
  const details = new Map<string, EntityCardFull>();
  const parents = new Map<string, EntityCard>();
  await Promise.all([
    ...entries.map(async ({ item }, index) => {
      if (index > 0 && !isReadingItem(item)) return;
      const detail = await fetchEntity(item.id, options).catch(() => null);
      if (detail?.id === item.id) details.set(item.id, detail);
    }),
    (async () => {
      // A series can be one hop away, or two when a volume or season is present.
      let children = entries.map(entry => entry.item).filter(isChapter);
      for (let level = 0; level < 2; level++) {
        const ids = children.flatMap(child => child.parentEntityId && !parents.has(child.parentEntityId) ? [child.parentEntityId] : []);
        if (!ids.length || signal.aborted) break;
        children = await fetchEntityThumbnails(ids, options).catch(() => []);
        for (const parent of children) parents.set(parent.id, parent);
      }
    })(),
  ]);
  const context = { details, parents };
  if (!signal.aborted) remembered = { key: contextKey(entries, hideNsfw), context };
  return context;
}

function timeLeft(item: EntityCard, progress: number) {
  const duration = Number(item.durationSeconds);
  if (!(duration > 0)) return null;
  const left = Math.ceil(duration - (Number(item.resumeSeconds) || duration * progress));
  if (left <= 0) return null;
  const minutes = Math.ceil(left / 60);
  const hours = Math.floor(minutes / 60);
  return left < 60 ? `${left}s left` : hours
    ? `${hours}h${minutes % 60 ? ` ${minutes % 60}m` : ""} left`
    : `${minutes}m left`;
}

export function describeActivity(entry: HomeActivity, context?: ActivityContext) {
  const { item } = entry;
  const detail = context?.details.get(item.id);
  const capabilities = detail?.capabilities ?? [];
  const parent = item.parentEntityId ? context?.parents.get(item.parentEntityId) : undefined;
  const series = parent?.parentEntityId ? context?.parents.get(parent.parentEntityId) : undefined;
  const { progress, listeningProgress, separateProgress } = thumbnailProgress(item);
  const listening = item.kind === ENTITY_KIND.audioTrack
    || homeBookUsesAudio(item, detail);
  const reading = !listening && isReadingItem(item);
  const watching = item.kind === ENTITY_KIND.movie || item.kind === ENTITY_KIND.video || item.kind === ENTITY_KIND.videoEpisode
    || item.kind === ENTITY_KIND.videoSeries || item.kind === ENTITY_KIND.videoSeason;
  const detailsOnly = item.isWanted || !(reading || watching || listening);
  const position = reading ? singleFileBookProgressDisplay(detail)?.positionLabel : null;
  const dates = getCapability(capabilities, CAPABILITY_KIND.dates)?.items ?? [];
  const year = [ENTITY_DATE_TYPE.release, ENTITY_DATE_TYPE.theatricalRelease, ENTITY_DATE_TYPE.premiere, ENTITY_DATE_TYPE.air]
    .map(code => dates.find(date => date.code === code)?.value.match(/^\d{4}/)?.[0]).find(Boolean);
  const backdrop = watching ? getImagesCapability(capabilities)?.items.find(image => image.kind === ENTITY_FILE_ROLE.backdrop)?.path : undefined;
  const root = isChapter(item) ? series ?? parent : undefined;
  const title = root?.title ?? item.title;
  const subtitle = root
    ? [series ? parent?.title : null, item.title].filter(Boolean).join(" · ")
    : item.subtitle || (watching ? year : null);
  const fraction = (listening ? listeningProgress : progress) ?? progress ?? 0;
  const percent = Math.round(fraction * 100);
  const remaining = (watching || listening) ? timeLeft(item, fraction) : null;
  const secondary = separateProgress && !listening && listeningProgress ? Math.round(listeningProgress * 100) : null;
  return {
    ...entry, detail, detailsOnly, title, subtitle, backdrop, reading, listening, percent, secondary,
    position: position || remaining || (percent ? `${percent}%` : null),
    eyebrow: reading ? "Continue reading" : listening ? "Continue listening" : watching ? "Continue watching" : "Continue",
    action: detailsOnly ? "Details" : reading ? "Resume reading" : listening ? "Resume listening" : "Resume",
  };
}
