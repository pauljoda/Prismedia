<script lang="ts">
  import { onMount } from "svelte";
  import { ArrowLeft, Check, Radar, Settings2 } from "@lucide/svelte";
  import { Button, buttonVariants } from "@prismedia/ui-svelte";
  import { listSeriesOptimizations } from "$lib/api/generated/prismedia";
  import type { SeriesOptimizationView } from "$lib/api/generated/model";
  import { ENTITY_KIND } from "$lib/api/generated/codes";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { fetchEntities } from "$lib/api/entities";
  import { EntityPicker } from "$lib/components/forms";
  import EpisodeOptimization from "$lib/components/assistant/EpisodeOptimization.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import { useAppChrome } from "$lib/stores/app-chrome.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";

  const session = useSession();
  const chrome = useAppChrome();
  const nsfw = useNsfw();
  let plans = $state.raw<SeriesOptimizationView[]>([]);
  let selected = $state<string | null>(null);
  let error = $state(false);
  let generation = 0;
  const active = $derived(selected ?? plans[0]?.seriesId);
  const caughtUp = $derived(plans.filter(item => item.caughtUp).length);
  const recoverable = $derived(plans.reduce((count, item) => count + item.changes.filter(change => change.restoreUntil).length, 0));
  async function search(query: string) {
    const result = await fetchEntities({ query, kind: ENTITY_KIND.videoSeries, limit: 15, hideNsfw: nsfw.mode === "off" });
    return result.items.map(item => ({ id: item.id, title: item.title, thumbnailUrl: null }));
  }
  async function refresh() {
    if (!session.isAdmin) return;
    const ticket = ++generation;
    try {
      const data = unwrapGenerated<SeriesOptimizationView[]>(await listSeriesOptimizations({ showNsfw: nsfw.mode !== "off" }), "Couldn’t read plans.");
      if (ticket === generation) { plans = data; error = false; }
    } catch { if (ticket === generation) error = true; }
  }
  $effect(() => chrome.setBreadcrumbs([{ label: "Assistant", href: "/assistant" }, { label: "Monitoring" }]));
  $effect(() => {
    nsfw.mode;
    plans = [];
    selected = null;
    void refresh();
    return () => { generation++; };
  });
  onMount(() => {
    const interval = setInterval(() => { if (!document.hidden) void refresh(); }, 30000);
    return () => clearInterval(interval);
  });
</script>

<svelte:head><title>Series monitoring · Prismedia</title></svelte:head>
<div class="mx-auto flex w-full max-w-6xl flex-col gap-6 p-4 sm:p-8">
  <div class="flex items-center justify-between">
    <a href="/assistant" class={buttonVariants({ variant: "ghost", size: "sm" })}><ArrowLeft class="size-4" /> Assistant</a>
    {#if session.isAdmin}<a href="/settings/assistant" class={buttonVariants({ variant: "ghost", size: "sm" })}><Settings2 class="size-4" /> Models</a>{/if}
  </div>
  <header>
    <h1 class="font-heading text-2xl font-semibold text-text-primary">Series monitoring</h1>
    <p class="mt-1 text-sm text-text-secondary">{plans.length} series · {caughtUp} caught up · {recoverable} originals in trash</p>
  </header>
  {#if !session.isAdmin}
    <p>Only administrators can manage series monitoring.</p>
  {:else}
    {#if error}<p role="alert">Couldn’t load monitored series. <Button size="sm" onclick={refresh}>Retry</Button></p>{/if}
    <div class="grid items-start gap-5 md:grid-cols-[16rem_minmax(0,1fr)]">
      <aside class="flex min-w-0 flex-col gap-3">
        <EntityPicker mode="single" values={[]} onChange={items => selected = items[0]?.id ?? null}
          onSearch={search} placeholder="Find a series…" label="Monitor a series" />
        <nav aria-label="Monitored series" class="flex max-h-52 flex-col gap-1 overflow-y-auto md:max-h-[60dvh]">
          {#each plans as item (item.seriesId)}
            <Button variant={active === item.seriesId ? "secondary" : "ghost"} class="h-auto justify-start py-3 text-left"
              aria-pressed={active === item.seriesId} onclick={() => selected = item.seriesId}>
              {#if item.caughtUp}<Check class="size-4" />{:else}<Radar class="size-4" />{/if}
              <span class="min-w-0">
                <span class="block truncate">{item.title}</span>
                <span class="block text-xs font-normal text-text-muted">{item.caughtUp ? "Caught up" : item.running ? "Checking" : item.preferences?.enabled ? "Monitoring" : "Paused"}</span>
              </span>
            </Button>
          {/each}
        </nav>
      </aside>
      {#if active}
        {#key active}<EpisodeOptimization seriesId={active} dashboard onchange={refresh} />{/key}
      {:else}
        <div class="grid justify-items-center gap-3 py-12 text-center">
          <Radar class="size-8 text-text-muted" />
          <h2 class="font-heading text-lg font-semibold">Which series should I look after?</h2>
          <p class="max-w-sm text-sm text-text-secondary">Choose a series from your library to fill wanted gaps or improve older copies. Review the plan once and follow progress here.</p>
        </div>
      {/if}
    </div>
  {/if}
</div>
