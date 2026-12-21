import { fetchEntityThumbnails } from "$lib/api/entities";
import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
import { useNsfw } from "$lib/nsfw/store.svelte";

/** Load artwork once per visible list, including when a poll replaces rows with the same IDs. */
export function monitorArtwork(visible: () => string[]) {
  const nsfw = useNsfw();
  const key = $derived([...new Set(visible())].sort().join(","));
  let cards = $state.raw(new Map<string, EntityThumbnailCard>());
  $effect(() => {
    const ids = key ? key.split(",") : [];
    const hideNsfw = nsfw.mode !== "show";
    const controller = new AbortController();
    cards = new Map();
    async function load() {
      for (let start = 0; start < ids.length; start += 50) {
        const batch = await fetchEntityThumbnails(ids.slice(start, start + 50), {
          hideNsfw, signal: controller.signal,
        }).catch(() => []);
        if (controller.signal.aborted) return;
        const next = new Map(cards);
        for (const item of batch) next.set(item.id, entityCardToThumbnailCard(item));
        cards = next;
      }
    }
    void load();
    return () => controller.abort();
  });
  return (id: string) => cards.get(id);
}
