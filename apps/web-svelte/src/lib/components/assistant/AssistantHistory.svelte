<script lang="ts">
  import { untrack } from "svelte";
  import { ArrowUpRight, Check, ChevronLeft, ChevronRight, History, RefreshCw } from "@lucide/svelte";
  import { Button, Select, Sheet } from "@prismedia/ui-svelte";
  import { ASSISTANT_ACTIVITY_SOURCE as Source, ENTITY_KIND } from "$lib/api/generated/codes";
  import type { AssistantActivityItem, AssistantActivityPage } from "$lib/api/generated/model";
  import { getAssistantActivityHistory } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import { upgradeTabId } from "$lib/assistant/upgrade-tab";
  import { resolveEntityHref } from "$lib/entities/entity-codes";

  let { snapshot, onnavigate }: { snapshot?: AssistantActivityPage; onnavigate?: () => void } = $props();
  const session = useAssistantSession();
  const labels: Record<string, string> = {
    [Source.chat]: "Chat actions", [Source.upgrades]: "Episode upgrades", [Source.monitoring]: "Series checks",
    [Source.metadata]: "Metadata", [Source.searches]: "Content searches", [Source.findings]: "Library findings",
  };
  const rangeLabel = (days: number) => !days ? "All retained history" : days === 1 ? "Last 24 hours" : `Last ${days} days`;
  const ranges = $derived([...new Set([1, 7, 30, 90, Number(snapshot?.days ?? 7), 0])]
    .map(days => ({ value: String(days), label: rangeLabel(days) })));
  const timestamp = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

  let open = $state(false);
  let page = $state<AssistantActivityPage | null>(null);
  let loading = $state(false);
  let failed = $state(false);
  let days = $state(7);
  let source = $state("");
  let changesOnly = $state(false);
  let offset = $state(0);
  let asOf = $state<string>();
  let previous = $state<number[]>([]);
  let request = $state(0);
  let list = $state<HTMLDivElement>();
  const snapshotChanges = $derived(snapshot?.counts.reduce((n, c) => n + Number(c.changes), 0) ?? 0);
  const changes = $derived(page?.counts.reduce((n, c) => n + Number(c.changes), 0) ?? 0);
  const end = $derived(offset + (page?.items.length ?? 0));

  function browse() {
    days = Number(snapshot?.days ?? 7);
    source = snapshot?.source ?? "";
    changesOnly = snapshot?.changesOnly ?? false;
    reset();
    asOf = snapshot?.asOf;
    open = true;
  }

  function reset() {
    offset = 0;
    previous = [];
    asOf = undefined;
    request++;
  }

  // Reauthorize each page, including when entering from an old conversation.
  $effect(() => {
    if (!open) return;
    const controller = new AbortController();
    const filter = { days, source: source || undefined, changesOnly, offset, asOf: untrack(() => asOf), ...session.visibility };
    request;
    loading = true;
    failed = false;
    page = null;
    void getAssistantActivityHistory(filter, { signal: controller.signal }).then(response => {
      if (controller.signal.aborted) return;
      page = unwrapGenerated<AssistantActivityPage>(response, "Couldn’t read AI activity.");
      asOf = page.asOf;
      if (list) list.scrollTop = 0;
    }).catch(() => {
      if (!controller.signal.aborted) failed = true;
    }).finally(() => {
      if (!controller.signal.aborted) loading = false;
    });
    return () => controller.abort();
  });

  function link(row: AssistantActivityItem) {
    if (row.conversationId) return `/assistant/${row.conversationId}`;
    if (row.seriesId) {
      const series = resolveEntityHref(ENTITY_KIND.videoSeries, row.seriesId);
      if (series) return series + "?tab=" + upgradeTabId;
    }
    if (row.entityId && row.kind) return resolveEntityHref(row.kind, row.entityId);
  }
</script>

{#snippet rows(items: AssistantActivityItem[])}
  <ul class="min-w-0 divide-y divide-border-subtle">
    {#each items as row}
      {@const href = link(row)}
      <li class="flex min-w-0 items-start gap-2 py-2.5">
        <div class="min-w-0 flex-1 [overflow-wrap:anywhere]">
          <div class="flex flex-wrap items-center gap-x-2 text-xs text-text-muted">
            {#if row.changed}<Check class="size-3.5 text-text-primary" aria-label="Change" />{/if}
            <span>{labels[row.source]}</span>
            <time class="ml-auto" datetime={row.at}>{timestamp.format(new Date(row.at))}</time>
          </div>
          {#if href}
            <a class="text-sm font-medium text-text-primary hover:underline" {href} onclick={() => { open = false; onnavigate?.(); }}>
              {row.title} <ArrowUpRight class="inline size-3.5 text-text-muted" />
            </a>
          {:else}
            <p class="text-sm font-medium text-text-primary">{row.title}</p>
          {/if}
          <p class="text-sm text-text-secondary">{row.detail}</p>
        </div>
      </li>
    {/each}
  </ul>
{/snippet}

{#if snapshot}
  <section aria-label="AI activity" class="min-w-0 rounded-lg border border-border-subtle bg-surface-1 px-3">
    <div class="flex flex-wrap items-center justify-between gap-1 py-2 text-sm">
      <span class="font-medium">
        {snapshotChanges} {snapshotChanges === 1 ? "change" : "changes"}
        {#if !snapshot.changesOnly}
          <span class="font-normal text-text-secondary"> · {snapshot.total} {Number(snapshot.total) === 1 ? "record" : "records"}</span>
        {/if}
      </span>
      <span class="text-xs text-text-muted">{snapshot.source ? labels[snapshot.source] + " · " : ""}{rangeLabel(Number(snapshot.days))}</span>
    </div>
    {@render rows(snapshot.items.slice(0, 3))}
    <div class="flex flex-wrap items-center justify-between gap-1 border-t border-border-subtle py-1">
      <time class="text-xs text-text-muted" datetime={snapshot.asOf}>As of {timestamp.format(new Date(snapshot.asOf))}</time>
      <Button size="sm" variant="ghost" class="-mr-2" onclick={browse}>
        View activity <ChevronRight class="size-3.5" />
      </Button>
    </div>
  </section>
{:else}
  <Button variant="ghost" size="icon-sm" title="AI activity" aria-label="AI activity" onclick={browse}>
    <History class="size-4" />
  </Button>
{/if}

<Sheet.Root bind:open>
  <Sheet.Content side="right" class="flex w-full flex-col gap-0 p-0 sm:max-w-[34rem]">
    <Sheet.Header class="px-4 pt-4 pb-3"><Sheet.Title>AI activity</Sheet.Title></Sheet.Header>
    <div class="flex flex-wrap gap-2 px-4 pb-2">
      <div class="min-w-36 flex-1">
        <Select size="sm" ariaLabel="Time period" options={ranges} value={String(days)}
          onchange={value => { days = Number(value); reset(); }} />
      </div>
      {#if page?.includesBackground !== false}
        <div class="min-w-40 flex-1">
          <Select size="sm" ariaLabel="Activity source" value={source} placeholder="All sources"
            options={[{ value: "", label: "All sources" }, ...Object.entries(labels).map(([value, label]) => ({ value, label }))]}
            onchange={value => { source = value; reset(); }} />
        </div>
      {/if}
    </div>
    <div class="flex flex-wrap items-center gap-1 border-b border-border-subtle px-4 pb-2">
      <Button size="sm" variant={changesOnly ? "ghost" : "secondary"} aria-pressed={!changesOnly}
        onclick={() => { changesOnly = false; reset(); }}>All activity</Button>
      <Button size="sm" variant={changesOnly ? "secondary" : "ghost"} aria-pressed={changesOnly}
        onclick={() => { changesOnly = true; reset(); }}>Changes{page ? ` (${changes})` : ""}</Button>
      <Button size="icon-sm" variant="ghost" aria-label="Refresh activity" class="ml-auto" onclick={reset}>
        <RefreshCw class="size-3.5" />
      </Button>
    </div>
    <div bind:this={list} class="min-h-0 flex-1 overflow-y-auto px-4" aria-busy={loading}>
      {#if failed}
        <p role="alert" class="py-3 text-sm">Couldn’t read AI activity.</p>
        <Button size="sm" variant="secondary" onclick={() => request++}>Try again</Button>
      {:else if page}
        {#if page.items.length}
          {@render rows(page.items)}
        {:else}
          <p class="py-5 text-sm text-text-secondary">{changesOnly ? "No changes match these filters." : "No activity matches these filters."}</p>
        {/if}
        <p class="py-3 text-xs text-text-muted">
          {#if page.includesBackground}
            As of {timestamp.format(new Date(page.asOf))}. Changes include reversals. Searches cover up to 30 days. Inspections show the latest finding.
          {:else}
            Only your chat actions are shown. Background activity is available to administrators.
          {/if}
        </p>
      {:else}
        <p role="status" class="py-3 text-sm text-text-muted">Loading activity…</p>
      {/if}
    </div>
    {#if page && (previous.length || end < Number(page.total))}
      <footer class="flex items-center gap-2 border-t border-border-subtle p-3">
        <span class="mr-auto text-xs text-text-secondary" aria-live="polite">{offset + 1}–{end} of {page.total}</span>
        <Button variant="ghost" size="sm" disabled={!previous.length} onclick={() => { offset = previous.pop() ?? 0; }}>
          <ChevronLeft class="size-4" /> Previous
        </Button>
        <Button variant="secondary" size="sm" disabled={!page.items.length || end >= Number(page.total)}
          onclick={() => { previous.push(offset); offset = end; }}>Next <ChevronRight class="size-4" /></Button>
      </footer>
    {/if}
  </Sheet.Content>
</Sheet.Root>
