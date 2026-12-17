import { addCollectionItems, createCollection, fetchCollectionItems } from "$lib/api/collections";
import { fetchEntities, type EntityCard } from "$lib/api/entities";
import { COLLECTION_MODE, ENTITY_KIND } from "$lib/api/generated/codes";
import { isAudioCollectionMemberKind } from "$lib/entities/audio-track-collections";
import type { CollectionItem } from "./models";

/** Notify mounted grids after saving from the persistent player. */
export const PLAYLIST_SAVED_EVENT = "prismedia:playlist-saved";

/** A retry after an interrupted add targets the same collection. Adding existing members is idempotent. */
export class PlaylistSave {
  private created?: { id: string; title: string };

  get title() { return this.created?.title; }

  async save(title: string, trackIds: string[]) {
    // Manual collections store each entity once, in its first playback position.
    const items = [...new Set(trackIds)].map(entityId => ({ entityType: ENTITY_KIND.audioTrack, entityId }));
    if (!items.length || !title.trim()) throw new Error("Name the playlist and include at least one track.");
    const retry = Boolean(this.created);
    this.created ??= await createCollection({ title: title.trim(), mode: COLLECTION_MODE.manual });
    const { count } = await addCollectionItems(this.created.id, { items });
    if (retry || count !== items.length) {
      const members = await fetchCollectionItems(this.created.id);
      const added = new Set(members.map(item => item.entityId));
      if (items.some(item => !added.has(item.entityId))) throw new Error("Some tracks weren’t added.");
    }
    return this.created;
  }
}

export interface MusicCollection {
  collection: EntityCard;
  music: CollectionItem[];
  mixed: boolean;
}

/** Count direct members, without suggesting that an album counts as one song. */
export function playlistSummary(music: CollectionItem[], mixed: boolean): string {
  const groups = [
    [ENTITY_KIND.musicArtist, "artist"],
    [ENTITY_KIND.audioLibrary, "album"],
    [ENTITY_KIND.audioTrack, "track"],
  ] as const;
  const parts = groups.flatMap(([kind, label]) => {
    const count = music.filter(item => item.entityType === kind).length;
    return count ? [`${count} ${label}${count === 1 ? "" : "s"}`] : [];
  });
  if (mixed) parts.push("Mixed");
  return parts.join(" · ");
}

/** Include mixed collections, retaining only visible music members for playback. */
export async function loadPlaylists(hideNsfw: boolean, signal: AbortSignal) {
  const playlists: MusicCollection[] = [];
  const visited = new Set<string>();
  const seen = new Set<string>();
  let failures = 0;
  let cursor: string | undefined;
  do {
    signal.throwIfAborted();
    const page = await fetchEntities({ kind: ENTITY_KIND.collection, hideNsfw, cursor, limit: 250 }, { signal });
    const collections = page.items.filter(({ id }) => {
      if (seen.has(id)) return false;
      seen.add(id);
      return true;
    });
    // Membership is available per collection only. Bound fan-out even on large libraries.
    const concurrency = 6;
    for (let index = 0; index < collections.length; index += concurrency) {
      signal.throwIfAborted();
      const batch = await Promise.all(collections.slice(index, index + concurrency).map(async collection => {
        try {
          const items = await fetchCollectionItems(collection.id, { signal, hideNsfw });
          const music = items.filter(item => isAudioCollectionMemberKind(item.entityType));
          if (music.length) return { collection, music, mixed: music.length !== items.length };
        } catch {
          signal.throwIfAborted();
          failures++;
        }
      }));
      for (const result of batch) if (result) playlists.push(result);
    }
    cursor = page.nextCursor ?? undefined;
    if (!cursor || visited.has(cursor)) break;
    visited.add(cursor);
  } while (cursor);
  return { playlists, failures };
}
