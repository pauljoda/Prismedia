<!--
  Development gallery for the assistant: a fixed conversation that carries every kind of reply
  part, plus the live states (thinking, searching, answering) and the empty state, rendered with
  the real chat components. Fixtures borrow real titles from the library for artwork and links.
-->
<script lang="ts">
  import { onMount } from "svelte";
  import { Button, cn } from "@prismedia/ui-svelte";
  import { fetchEntities, fetchEntityChildren } from "$lib/api/entities";
  import { ENTITY_KIND } from "$lib/api/generated/codes";
  import type { EntityThumbnail } from "$lib/api/generated/model";
  import { buildAssistantDemo, type AssistantDemoLibrary, type AssistantDemoScene } from "$lib/assistant/assistant-demo";
  import { useAppChrome } from "$lib/stores/app-chrome.svelte";
  import AssistantChat from "$lib/components/assistant/AssistantChat.svelte";
  import AssistantMark from "$lib/components/assistant/AssistantMark.svelte";

  const chrome = useAppChrome();
  const SCENES: { id: AssistantDemoScene; label: string }[] = [
    { id: "gallery", label: "All reply parts" },
    { id: "thinking", label: "Thinking" },
    { id: "searching", label: "Searching" },
    { id: "answering", label: "Answering" },
    { id: "empty", label: "Empty" },
  ];

  let scene = $state<AssistantDemoScene>("gallery");
  let library = $state<AssistantDemoLibrary>({ series: [], movies: [], episodes: [] });
  let narrow = $state(false);

  const messages = $derived(buildAssistantDemo(library, scene));
  const streaming = $derived(scene === "thinking" || scene === "searching" || scene === "answering");

  onMount(() => {
    void loadLibrary();
    return chrome.setBreadcrumbs([{ label: "Assistant", href: "/assistant" }, { label: "Demo" }]);
  });

  /** Borrows a series with its first season's episodes, and a few films. */
  async function loadLibrary() {
    try {
      const [series, movies] = await Promise.all([
        fetchEntities({ kind: ENTITY_KIND.videoSeries, limit: 6 }),
        fetchEntities({ kind: ENTITY_KIND.movie, limit: 6 }),
      ]);
      let episodes: EntityThumbnail[] = [];
      const first = series.items[0];
      if (first) {
        const seasons = (await fetchEntityChildren([first.id]))[0]?.items ?? [];
        const parent = seasons.find((item) => item.kind === ENTITY_KIND.videoSeason) ?? null;
        episodes = parent ? ((await fetchEntityChildren([parent.id]))[0]?.items ?? []) : seasons;
      }
      library = { series: series.items, movies: movies.items, episodes };
    } catch {
      // Fixtures fall back to made-up titles without artwork.
    }
  }
</script>

<svelte:head><title>Assistant demo · Prismedia</title></svelte:head>

{#snippet header()}
  <header class="flex h-12 shrink-0 items-center gap-2 border-b border-border-subtle px-3">
    <AssistantMark size={20} working={streaming} />
    <h1 class="font-heading text-sm font-semibold text-text-primary">Demo conversation</h1>
    <span class="rounded-xs border border-border-subtle px-1.5 tabular-nums text-caption text-text-muted">DEV</span>
  </header>
  <div class="assistant-beam shrink-0" data-active={streaming || undefined} aria-hidden="true"></div>
{/snippet}

<div class="-m-gutter flex h-[calc(100dvh-var(--prismedia-canvas-header-height)-var(--prismedia-mobile-nav-height))] min-h-0 flex-col md:h-[calc(100dvh-var(--prismedia-canvas-header-height))] md:flex-row">
  <aside class="flex shrink-0 gap-1 overflow-x-auto border-b border-border-subtle bg-surface-1 p-2 md:w-56 md:flex-col md:border-r md:border-b-0 md:p-3">
    <p class="hidden px-2 pb-1 tabular-nums text-mono-sm text-text-disabled md:block">Scene</p>
    {#each SCENES as item (item.id)}
      <Button variant={scene === item.id ? "secondary" : "ghost"} size="sm" class="shrink-0 justify-start"
        aria-pressed={scene === item.id} onclick={() => (scene = item.id)}>
        {item.label}
      </Button>
    {/each}
    <p class="hidden px-2 pt-3 pb-1 tabular-nums text-mono-sm text-text-disabled md:block">Width</p>
    <Button variant={narrow ? "secondary" : "ghost"} size="sm" class="hidden justify-start md:inline-flex" aria-pressed={narrow}
      onclick={() => (narrow = !narrow)}>
      Panel width
    </Button>
  </aside>
  <div class={cn("flex min-h-0 min-w-0 flex-1 justify-center", narrow && "bg-surface-0")}>
    {#key scene}
      {#if narrow}
        <AssistantChat layout="panel" demo={{ messages, streaming }} class="w-[26rem] border-x border-border-subtle" />
      {:else}
        <AssistantChat layout="page" demo={{ messages, streaming }} class="min-w-0 flex-1" {header} />
      {/if}
    {/key}
  </div>
</div>
