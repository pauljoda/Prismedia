<script lang="ts">
  import { Button } from "@prismedia/ui-svelte";
  import { Check, Play, RotateCcw } from "@lucide/svelte";
  import type { EntityThumbnail } from "$lib/api/entities";
  import Thumbnail from "../thumbnails/EntityThumbnail.svelte";
  import { episodeAvailable, episodeSeconds, episodeCode } from "$lib/entities/episode-playback";
  import { playEpisode } from "$lib/entities/play-episode";
  import { coalesceSharedSourceEpisodes, sharedSourceEpisodeDisplayTitle, sharedSourceEpisodeOverlay } from "$lib/entities/entity-shared-source-episodes";
  import { thumbnailsToCards } from "$lib/entities/entity-relationship-thumbnails";
  import { formatDuration, numberValue } from "$lib/utils/format";
  import NsfwBlur from "../nsfw/NsfwBlur.svelte";
  import EntityGrid from "./EntityGrid.svelte";

  let { items, season, currentId, prefsKey }: {
    items: EntityThumbnail[];
    season: number | null;
    currentId?: string | null;
    prefsKey: string;
  } = $props();
  const rows = $derived(coalesceSharedSourceEpisodes(items));
  const rowById = $derived(new Map(rows.map(item => [item.id, item])));
  const byId = $derived(new Map(items.map(item => [item.id, item])));
</script>

<EntityGrid cards={thumbnailsToCards(rows)} {prefsKey} initialSortBy="position" dockControls={false} showPagination={false}>
  {#snippet listContent(cards)}
    <ol aria-label="Episode list">
      {#each cards as card (card.entity.id)}
        {@const row = rowById.get(card.entity.id)!}
        {@const members = row.sharedSourceEpisodes?.map(member => byId.get(member.id)).filter((item): item is EntityThumbnail => Boolean(item)) ?? []}
        {@const item = members.find(member => member.id === currentId && episodeAvailable(member)) ?? members.find(episodeAvailable) ?? row}
        {@const title = sharedSourceEpisodeDisplayTitle(row)}
        {@const code = sharedSourceEpisodeOverlay(row)?.bottomLeft?.label ?? episodeCode(season, numberValue(item.sortOrder))}
        {@const watched = Number(item.progress) >= 1}
        {@const seconds = episodeSeconds(item)}
        {@const label = watched ? "Play again" : seconds ? "Resume" : "Play"}
        <li class:current={item.id === currentId && !watched}>
          <a href={`/videos/${item.id}`}>
            <div class="still" aria-hidden="true">
              <NsfwBlur isNsfw={row.isNsfw}>
                <Thumbnail {card} mediaOnly interactive={false} showBadges={false} hoverPreviewsEnabled={false} artworkReactive={false} />
              </NsfwBlur>
            </div>
            <div class="copy">
              <span class="utility">{code} {#if watched}<Check size={14} /> Watched{:else if !episodeAvailable(item)} · Unavailable{/if}</span>
              <strong>{title}</strong>
              {#if item.durationSeconds || seconds}
                <span class="duration">{seconds ? formatDuration(seconds) + " / " : ""}{formatDuration(Number(item.durationSeconds)) ?? ""}</span>
              {/if}
            </div>
          </a>
          {#if episodeAvailable(item)}
            <Button variant="outline" size="detail-icon" aria-label={`${label} ${title}`} title={label}
              onclick={() => void playEpisode(item.id, watched)}>
              {#if watched}<RotateCcw />{:else}<Play fill="currentColor" />{/if}
            </Button>
          {/if}
        </li>
      {/each}
    </ol>
  {/snippet}
</EntityGrid>

<style>
  ol { margin: 0; padding: 0; list-style: none; }
  li, a { display: flex; align-items: center; gap: var(--spacing-control-pad); }
  li { padding: var(--spacing-control-gap) var(--spacing-control-pad); border-bottom: 1px solid var(--color-border); }
  li.current { background: var(--color-surface-2); box-shadow: inset 3px 0 var(--color-text-secondary); }
  a { flex: 1; min-width: 0; color: inherit; text-decoration: none; }
  a:hover strong { text-decoration: underline; }
  .still { position: relative; flex: none; width: clamp(5rem, 16vw, 11rem); aspect-ratio: 16/9; overflow: hidden; border-radius: var(--radius-sm); background: var(--color-surface-2); }
  .copy { display: grid; gap: .25rem; overflow-wrap: anywhere; }
  strong { font: 600 1rem/1.3 var(--font-heading); }
  .utility, .duration { display: flex; align-items: center; gap: .3rem; font: var(--text-caption)/1.4 var(--font-mono); color: var(--color-text-secondary); }
  @media (max-width: 600px) {
    li { padding-inline: var(--spacing-control-gap); }
    li, a { gap: var(--spacing-detail-gap); }
  }
</style>
