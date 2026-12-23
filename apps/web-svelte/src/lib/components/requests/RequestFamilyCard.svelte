<script module lang="ts">
  import type { Component } from "svelte";

  /** A source that can find one request kind: an installed provider or a connected catalog. */
  export interface RequestKindSource {
    id: string;
    name: string;
    iconUrl?: string | null;
  }

  /** One requestable kind inside a media family. */
  export interface RequestFamilyKind {
    kind: string;
    label: string;
    icon: Component;
    sources: RequestKindSource[];
  }
</script>

<script lang="ts">
  import { ChevronRight } from "@lucide/svelte";
  import { Button, PaperCut, cn } from "@prismedia/ui-svelte";
  import PluginIcon from "$lib/components/plugins/PluginIcon.svelte";
  import { type MediaFamily } from "$lib/entities/media-families";

  interface Props {
    family: MediaFamily;
    kinds: RequestFamilyKind[];
    /** False while sources are still loading. */
    ready: boolean;
    onChoose: (kind: string) => void;
  }

  let { family, kinds, ready, onChoose }: Props = $props();
  const Icon = $derived(family.icon);
</script>

<!-- A media family as Request sees it: the kinds you can ask for and the sources that can find them. -->
<article
  class="family relative isolate flex min-w-0 flex-col overflow-hidden rounded-lg shadow-panel"
  style={family.paper.style}
  aria-label={family.label}
>
  <div class="cut" aria-hidden="true"><PaperCut at="calc(100% - 6.5rem)" sheets={4} /></div>
  <header class="flex items-center gap-3 px-4 pt-4 pb-3">
    <Icon class="size-6 shrink-0" color="var(--entity-accent)" aria-hidden="true" />
    <h3 class="min-w-0 max-w-[calc(100%-7rem)] flex-1 break-words text-lg">{family.label}</h3>
  </header>
  <ul class="kinds flex flex-1 flex-col p-2">
    {#each kinds as entry (entry.kind)}
      {@const KindIcon = entry.icon}
      <li>
        <Button
          variant="ghost"
          size="sm"
          class={cn("h-auto w-full justify-between gap-3 px-2 py-2 font-normal", ready && entry.sources.length === 0 && "opacity-50")}
          onclick={() => onChoose(entry.kind)}
        >
          <span class="flex min-w-0 items-center gap-2.5">
            <KindIcon class="size-4 shrink-0 text-text-muted" aria-hidden="true" />
            <span class="whitespace-normal text-left text-sm text-text-primary [overflow-wrap:anywhere]">{entry.label}</span>
          </span>
          <span class="flex shrink-0 items-center gap-1.5">
            {#each entry.sources.slice(0, 4) as source (source.id)}
              <span title={source.name}><PluginIcon name={source.name} iconUrl={source.iconUrl} class="size-5" /></span>
            {/each}
            {#if entry.sources.length > 4}
              <span class="tabular-nums text-caption text-text-muted">+{entry.sources.length - 4}</span>
            {/if}
            <ChevronRight class="size-3.5 text-text-muted" aria-hidden="true" />
          </span>
        </Button>
      </li>
    {/each}
  </ul>
</article>

<style>
  .family { background: var(--entity-deep); transition: transform var(--duration-normal) var(--ease-enter), box-shadow var(--duration-normal) var(--ease-default); }
  .family:hover { transform: translateY(-3px); box-shadow: var(--shadow-elevated); }
  .cut { position: absolute; inset: 0 0 auto; z-index: -1; height: 5.5rem; }
  .kinds { background: var(--paper-grain) 0 0 / 256px var(--color-surface-1); box-shadow: 0 -2px 6px rgb(0 0 0 / 0.32); }
</style>
