<!--
  Titles a step found or read. One title shows as a card with its overview; several scroll
  sideways as posters, so a reply stays short however many titles match.
-->
<script lang="ts">
  import { Badge, cn } from "@prismedia/ui-svelte";
  import { episodeTitle, type AssistantEntityFacts } from "$lib/assistant/assistant-messages";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import { getEntityKindLabel } from "$lib/entities/entity-grid";
  import { episodeCode } from "$lib/entities/episode-playback";
  import AssistantArtwork from "./AssistantArtwork.svelte";

  interface Props {
    items: AssistantEntityFacts[];
    onnavigate?: () => void;
  }

  let { items, onnavigate }: Props = $props();

  function meta(item: AssistantEntityFacts) {
    const code = episodeCode(item.seasonNumber ?? null, item.episodeNumber ?? null);
    return [
      item.seriesTitle && code ? `${item.seriesTitle} · ${code}` : getEntityKindLabel(item.kind),
      item.childCount > 0 ? `${item.childCount} items` : null,
      item.details?.year ?? item.airDate?.slice(0, 4),
      item.details?.minutes ? `${item.details.minutes} min` : null,
    ].filter(Boolean).join(" · ");
  }

  function status(item: AssistantEntityFacts) {
    if (item.isWanted) return "Wanted";
    if (!item.owned && item.childCount === 0) return "Not in library";
    return null;
  }
</script>

{#if items.length === 1}
  {@const item = items[0]}
  {@const href = resolveEntityHref(item.kind, item.id)}
  <a href={href ?? undefined} onclick={() => onnavigate?.()}
    class="group flex gap-3 rounded-md border border-border-subtle bg-surface-2 p-2.5 transition-colors hover:border-border-default">
    <AssistantArtwork entityId={item.id} shape={item.seriesTitle ? "video" : "poster"} class={item.seriesTitle ? "w-32" : "w-16"} />
    <div class="min-w-0 flex-1 py-0.5">
      <p class="truncate tabular-nums text-mono-sm text-text-muted">{meta(item)}</p>
      <p class="line-clamp-2 font-heading text-sm font-semibold text-text-primary group-hover:underline">{episodeTitle(item.title, item.seriesTitle, episodeCode(item.seasonNumber ?? null, item.episodeNumber ?? null))}</p>
      {#if item.overview}<p class="mt-1 line-clamp-2 text-sm text-text-secondary">{item.overview}</p>{/if}
    </div>
    {#if status(item)}<Badge class="shrink-0 self-start">{status(item)}</Badge>{/if}
  </a>
{:else if items.length > 1}
  <ul class="-mx-1 flex snap-x gap-2.5 overflow-x-auto px-1 pb-1.5 [scrollbar-width:thin]" aria-label="Titles found">
    {#each items as item (item.id)}
      {@const href = resolveEntityHref(item.kind, item.id)}
      <li class="shrink-0 snap-start"><a {href} onclick={() => onnavigate?.()}
        class="group flex w-28 flex-col gap-1.5 rounded-sm focus-visible:shadow-focus-accent focus-visible:outline-none">
        <span class="relative">
          <AssistantArtwork entityId={item.id} shape="poster" class="w-full transition-[filter] group-hover:brightness-110" />
          {#if status(item)}
            <span class="absolute top-1.5 left-1.5 rounded-xs bg-surface-1 px-1.5 py-0.5 tabular-nums text-caption text-text-secondary">{status(item)}</span>
          {/if}
        </span>
        <span class={cn("line-clamp-2 text-sm leading-snug text-text-primary group-hover:underline")}>{item.title}</span>
        <span class="truncate tabular-nums text-mono-sm text-text-muted">{meta(item)}</span>
      </a></li>
    {/each}
  </ul>
{/if}
