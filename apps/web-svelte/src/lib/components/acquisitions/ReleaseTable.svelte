<script lang="ts">
  import { ArrowDown, ArrowUp, Ban, BookOpen, ChevronsUpDown, Columns2, Download, ExternalLink, FileText, Film, Headphones, Tag } from "@lucide/svelte";
  import { Table, Badge, Button, Checkbox, Select, Toggle, cn } from "@prismedia/ui-svelte";
  import { SvelteSet } from "svelte/reactivity";
  import type { Component } from "svelte";
  import { DOWNLOAD_PROTOCOL, RELEASE_REJECTION_REASON } from "$lib/api/generated/codes";
  import type { ReleaseCandidateView } from "$lib/api/generated/model";

  interface Props {
    candidates: ReleaseCandidateView[];
    /** Whether the acquisition is still awaiting a selection (enables the Download action). */
    canChoose: boolean;
    busy: boolean;
    onQueue: (candidate: ReleaseCandidateView) => void;
    /** Optional: blocklist a release so it is never grabbed (here or on a future search). */
    onBlocklist?: (candidate: ReleaseCandidateView) => void;
  }

  let { candidates, canChoose, busy, onQueue, onBlocklist }: Props = $props();

  type SortKey = "title" | "indexer" | "size" | "seeders" | "score";

  // Prowlarr embeds the category as a " » Other/Audio" breadcrumb at the end of the title (often after a
  // newline). Split it off so the title is clean and the category can render as its own type indicator.
  function splitCategory(rawTitle: string): { title: string; category: string | null } {
    const marker = rawTitle.lastIndexOf("»");
    if (marker === -1) {
      return { title: rawTitle.replace(/\s+/g, " ").trim(), category: null };
    }
    const title = rawTitle.slice(0, marker).replace(/\s+/g, " ").trim();
    const category = rawTitle.slice(marker + 1).replace(/\s+/g, " ").trim();
    return { title: title || rawTitle.trim(), category: category || null };
  }

  /** Maps a Prowlarr category breadcrumb to a type icon. */
  function categoryIcon(category: string | null): Component {
    const value = (category ?? "").toLowerCase();
    if (/audio|music|mp3|flac|audiobook|m4b/.test(value)) return Headphones;
    if (/book|ebook|comic|magazine/.test(value)) return BookOpen;
    if (/doc|pdf|epub|text/.test(value)) return FileText;
    if (/video|movie|tv|film/.test(value)) return Film;
    return Tag;
  }

  function formatBytes(bytes: number): string {
    if (!bytes || bytes <= 0) return "—";
    const mb = bytes / 1_000_000;
    return mb >= 1000 ? `${(mb / 1000).toFixed(2)} GB` : `${mb.toFixed(1)} MB`;
  }

  let sortKey = $state<SortKey>("score");
  let sortDir = $state<"asc" | "desc">("desc");
  // Rejected releases (wrong unit, below min seeders, etc.) are noise most of the time, so they're
  // hidden by default; the user can reveal every candidate to override a scoring decision by hand.
  let showOnlyRelevant = $state(true);
  let visibleCount = $state(10);
  const checked = new SvelteSet<string>();
  let comparing = $state(false);

  function published(value: string | null): string {
    if (!value) return "Unknown";
    const date = new Date(value);
    return Number.isFinite(date.getTime()) ? date.toLocaleDateString(undefined, { dateStyle: "medium" }) : "Unknown";
  }

  const acceptedCount = $derived(candidates.filter((candidate) => candidate.accepted).length);
  const hiddenCount = $derived(candidates.length - acceptedCount);
  // With nothing acceptable, filtering would empty the table — show everything so the picker still works.
  const filtering = $derived(showOnlyRelevant && acceptedCount > 0);

  const rows = $derived(
    candidates
      .filter((candidate) => !filtering || candidate.accepted)
      .map((candidate) => ({ candidate, ...splitCategory(candidate.title) })),
  );

  const sorted = $derived(
    [...rows].sort((a, b) => {
      const direction = sortDir === "asc" ? 1 : -1;
      switch (sortKey) {
        case "title":
          return a.title.localeCompare(b.title) * direction;
        case "indexer":
          return a.candidate.indexerName.localeCompare(b.candidate.indexerName) * direction;
        case "size":
          return (Number(a.candidate.sizeBytes) - Number(b.candidate.sizeBytes)) * direction;
        case "seeders":
          return (Number(a.candidate.seeders ?? 0) - Number(b.candidate.seeders ?? 0)) * direction;
        case "score":
          return (Number(a.candidate.score) - Number(b.candidate.score)) * direction;
      }
    }),
  );
  const compared = $derived(sorted.filter(row => checked.has(row.candidate.id)));
  // Refreshes and relevance changes may remove candidates. Never offer a stale choice.
  $effect(() => {
    const eligible = new Set(compared.map(row => row.candidate.id));
    for (const id of checked) if (!eligible.has(id)) checked.delete(id);
    if (eligible.size < 2) comparing = false;
  });

  const visibleRows = $derived(sorted.slice(0, visibleCount));
  const remainingCount = $derived(Math.max(0, sorted.length - visibleCount));
  const nextPageCount = $derived(Math.min(10, remainingCount));

  function loadMore() {
    visibleCount += 10;
  }

  function protocolLabel(protocol: ReleaseCandidateView["protocol"]): string {
    if (protocol === DOWNLOAD_PROTOCOL.usenet) return "Usenet";
    if (protocol === DOWNLOAD_PROTOCOL.soulseek) return "Soulseek";
    return "Torrent";
  }

  function protocolBadgeVariant(protocol: ReleaseCandidateView["protocol"]): "accent" | "default" | "info" {
    if (protocol === DOWNLOAD_PROTOCOL.usenet) return "info";
    if (protocol === DOWNLOAD_PROTOCOL.soulseek) return "accent";
    return "default";
  }

  // Text keys default to A→Z; numeric keys default to high→low (best first).
  function toggleSort(key: SortKey) {
    if (sortKey === key) {
      sortDir = sortDir === "asc" ? "desc" : "asc";
    } else {
      sortKey = key;
      sortDir = key === "title" || key === "indexer" ? "asc" : "desc";
    }
  }

  const columns: { key: SortKey; label: string; align: "left" | "right" }[] = [
    { key: "title", label: "Release", align: "left" },
    { key: "indexer", label: "Indexer", align: "left" },
    { key: "size", label: "Size", align: "right" },
    { key: "seeders", label: "Seeders", align: "right" },
    { key: "score", label: "Score", align: "right" },
  ];

  // Mobile sort control: headers are hidden on narrow screens, so expose the same sorts as a select.
  const mobileSortOptions = [
    { value: "score:desc", label: "Best match" },
    { value: "seeders:desc", label: "Most seeders" },
    { value: "size:desc", label: "Largest" },
    { value: "size:asc", label: "Smallest" },
    { value: "title:asc", label: "Title A–Z" },
  ];
  const mobileSortValue = $derived(`${sortKey}:${sortDir}`);
  function setMobileSort(value: string) {
    const [key, dir] = value.split(":");
    sortKey = key as SortKey;
    sortDir = dir === "asc" ? "asc" : "desc";
  }

  function rejectionText(candidate: ReleaseCandidateView): string {
    return candidate.rejections.map((reason) => String(reason).replace(/-/g, " ")).join(", ");
  }

  const nonQueueableRejections: ReadonlySet<ReleaseCandidateView["rejections"][number]> = new Set([
    RELEASE_REJECTION_REASON.unsupportedFormat,
    RELEASE_REJECTION_REASON.wrongProtocol,
    RELEASE_REJECTION_REASON.noDownloadLink,
    RELEASE_REJECTION_REASON.blocklisted,
    RELEASE_REJECTION_REASON.dangerousContent,
  ]);

  /** Manual picks may override profile and identity scoring, but never a release Prismedia cannot safely queue. */
  function canManuallyQueue(candidate: ReleaseCandidateView): boolean {
    return !candidate.rejections.some((reason) => nonQueueableRejections.has(reason));
  }
</script>

{#snippet compareChoice(c: ReleaseCandidateView, title: string)}
  {#if sorted.length > 1}
    <Checkbox size="md" checked={checked.has(c.id)} aria-label={`Compare ${title} from ${c.indexerName}`}
      onchange={selected => { if (selected) checked.add(c.id); else checked.delete(c.id); }} />
  {/if}
{/snippet}

{#snippet releaseActions(c: ReleaseCandidateView)}
  <div class="flex flex-wrap items-center justify-end gap-1.5">
    {#if c.infoUrl}
      <a href={c.infoUrl} target="_blank" rel="noopener noreferrer" title="Open release page" aria-label="Open release page"
        class="inline-grid size-8 place-items-center rounded-xs text-text-muted transition-colors hover:bg-surface-3 hover:text-text-primary">
        <ExternalLink class="size-4" aria-hidden="true" />
      </a>
    {/if}
    {#if onBlocklist && c.accepted}
      <Button size="icon-sm" variant="ghost" onclick={() => onBlocklist?.(c)} disabled={busy} title="Blocklist this release" aria-label="Blocklist release">
        <Ban aria-hidden="true" />
      </Button>
    {/if}
    {#if canChoose && canManuallyQueue(c)}
      <Button size="sm" variant={c.accepted ? "primary" : "secondary"} onclick={() => onQueue(c)} disabled={busy}>
        <Download data-icon="inline-start" />
        {c.accepted ? "Download" : "Download anyway"}
      </Button>
    {/if}
  </div>
{/snippet}

<!-- The table/cards split queries this container's width (not the viewport): the picker mounts inside
     entity detail panels and the request hub, so available width is what decides whether the fixed-column
     table actually fits. -->
<div class="release-list">
<!-- Controls: relevance filter (hides rejected releases) + card-mode sort (table headers hidden on cards). -->
<div class="mb-2 flex flex-wrap items-center justify-between gap-2">
  <div class="flex flex-wrap items-center gap-2">
    {#if sorted.length > 1}
      <Button variant={comparing ? "primary" : "secondary"} size="sm" aria-pressed={comparing}
        disabled={compared.length < 2} onclick={() => comparing = !comparing}>
        <Columns2 data-icon="inline-start" />
        {comparing ? "All releases" : compared.length ? `Compare ${compared.length}` : "Compare"}
      </Button>
      {#if compared.length}
        <Button variant="ghost" size="sm" onclick={() => checked.clear()}>Clear selection</Button>
      {/if}
    {/if}
    <span class="text-caption text-text-muted">{acceptedCount} of {candidates.length} match the profile</span>
  </div>
  {#if hiddenCount > 0 && acceptedCount > 0}
    <label class="flex items-center gap-2 text-[0.78rem] text-text-secondary">
      <Toggle
        size="sm"
        checked={showOnlyRelevant}
        onchange={(value) => (showOnlyRelevant = value)}
        ariaLabel="Show only relevant releases"
      />
      <span>Show only relevant</span>
      <span class="font-mono text-[0.68rem] text-text-muted">
        {filtering ? `${hiddenCount} hidden` : `${hiddenCount} rejected`}
      </span>
    </label>
  {/if}
  {#if !comparing}
  <label class="card-sort flex items-center gap-2">
    <span class="text-label text-text-muted">Sort</span>
    <Select size="sm" value={mobileSortValue} options={mobileSortOptions} onchange={setMobileSort} />
  </label>
  {/if}
</div>

{#if comparing}
  <section aria-label="Release comparison" class="grid grid-cols-[repeat(auto-fit,minmax(min(100%,16rem),1fr))] gap-3">
    {#each compared as row (row.candidate.id)}
      {@const c = row.candidate}
      <article class="flex min-w-0 flex-col gap-3 rounded-[var(--radius-md)] border border-border-default bg-surface-1 p-3 [overflow-wrap:anywhere]">
        <div class="flex flex-wrap items-center justify-between gap-2">
          <Badge variant={protocolBadgeVariant(c.protocol)}>{protocolLabel(c.protocol)}</Badge>
          <span class="font-mono text-caption text-text-secondary">Score {Number(c.score).toFixed(0)}</span>
        </div>
        <h3 class="font-heading text-sm font-semibold">{row.title}</h3>
        <dl class="grid grid-cols-[auto_minmax(0,1fr)] gap-x-3 gap-y-1.5 text-caption text-text-muted [&>dd]:m-0 [&>dd]:text-right [&>dd]:text-text-primary [&>dd]:tabular-nums">
          <dt>Indexer</dt><dd>{c.indexerName}</dd>
          <dt>Size</dt><dd>{formatBytes(Number(c.sizeBytes))}</dd>
          <dt>Published</dt><dd>{published(c.publishedAt)}</dd>
          {#if c.seeders !== null || c.peers !== null}
            <dt>Seeders / peers</dt><dd>{c.seeders ?? "Unknown"} / {c.peers ?? "Unknown"}</dd>
          {/if}
          {#if row.category}<dt>Category</dt><dd>{row.category}</dd>{/if}
        </dl>
        {#if !c.accepted}
          <p class="text-caption text-warning-text">{rejectionText(c) || "Outside profile"}</p>
        {/if}
        <div class="mt-auto border-t border-border-subtle pt-2">{@render releaseActions(c)}</div>
      </article>
    {/each}
  </section>
{:else}
<!-- ── Wide container: sortable table ── -->
<!-- Long release names wrap in the remaining width, leaving actions aligned. -->
<div class="release-table rounded-sm border border-border-subtle">
  <Table.Root class="w-full table-fixed text-sm">
    <!-- Fixed widths for every column except the release title, which flexes to fill. This guarantees the
         actions column always fits the external-link, Download, and Block controls so they never overlap
         the Score column. -->
    <colgroup>
      <col style:width="2.5rem" />
      <col />
      <col style:width="7rem" />
      <col style:width="6rem" />
      <col style:width="6.5rem" />
      <col style:width="5.5rem" />
      <col style:width="13rem" />
    </colgroup>
    <Table.Header class="bg-surface-1 text-left text-[0.7rem] uppercase tracking-wide text-text-muted">
      <Table.Row>
        <Table.Head class="px-3 py-2"><span class="sr-only">Compare</span></Table.Head>
        {#each columns as col (col.key)}
          <Table.Head class={cn("px-3 py-2", col.align === "right" && "text-right")}>
            <Button variant="ghost" size="sm"
              type="button"
              onclick={() => toggleSort(col.key)}
              class={cn(
                "inline-flex items-center gap-1 px-0 text-xs uppercase tracking-normal transition-colors hover:text-text-primary",
                sortKey === col.key ? "text-text-accent" : "text-text-muted",
                col.align === "right" && "flex-row-reverse",
              )}
              aria-label={`Sort by ${col.label}`}
            >
              {col.label}
              {#if sortKey === col.key}
                {#if sortDir === "asc"}<ArrowUp class="h-3 w-3" />{:else}<ArrowDown class="h-3 w-3" />{/if}
              {:else}
                <ChevronsUpDown class="h-3 w-3 opacity-40" />
              {/if}
            </Button>
          </Table.Head>
        {/each}
        <Table.Head class="px-3 py-2"><span class="sr-only">Actions</span></Table.Head>
      </Table.Row>
    </Table.Header>
    <Table.Body>
      {#each visibleRows as row (row.candidate.id)}
        {@const c = row.candidate}
        {@const CatIcon = categoryIcon(row.category)}
        <Table.Row class={cn("border-t border-border-subtle", !c.accepted && !canManuallyQueue(c) && "opacity-55")}>
          <Table.Cell class="px-3 py-2 align-middle">
            {@render compareChoice(c, row.title)}
          </Table.Cell>
          <Table.Cell class="px-3 py-2">
            <div class="whitespace-normal text-sm font-medium text-text-primary [overflow-wrap:anywhere]">{row.title}</div>
            <div class="mt-1 flex flex-wrap items-center gap-2 text-caption text-text-muted">
              <Badge variant={protocolBadgeVariant(c.protocol)}>{protocolLabel(c.protocol)}</Badge>
              {#if row.category}<span class="inline-flex items-center gap-1 whitespace-normal"><CatIcon class="size-3" />{row.category}</span>{/if}
              {#if c.publishedAt}<span>{published(c.publishedAt)}</span>{/if}
            </div>
            {#if !c.accepted && c.rejections.length > 0}
              <div class="mt-1 whitespace-normal text-caption text-warning-text" title={rejectionText(c)}>{rejectionText(c)}</div>
            {/if}
          </Table.Cell>
          <Table.Cell class="whitespace-normal px-3 py-2 text-text-muted [overflow-wrap:anywhere]">{c.indexerName}</Table.Cell>
          <Table.Cell class="px-3 py-2 text-right text-text-muted">{formatBytes(Number(c.sizeBytes))}</Table.Cell>
          <Table.Cell class="px-3 py-2 text-right text-text-muted">{c.seeders ?? "—"}</Table.Cell>
          <Table.Cell class="px-3 py-2 text-right font-mono text-[0.72rem] text-text-muted">{Number(c.score).toFixed(0)}</Table.Cell>
          <Table.Cell class="px-3 py-2">
            {@render releaseActions(c)}
          </Table.Cell>
        </Table.Row>
      {/each}
    </Table.Body>
  </Table.Root>
  {#if remainingCount > 0}
    <div class="flex justify-center border-t border-border-subtle p-2.5">
      <Button size="sm" variant="secondary" onclick={loadMore} aria-label={`Load ${nextPageCount} more releases`}>
        Load more
      </Button>
    </div>
  {/if}
</div>

<!-- ── Narrow container: stacked cards (type+title, info, actions) ── -->
<div class="release-cards space-y-2">
  {#each visibleRows as row (row.candidate.id)}
    {@const c = row.candidate}
    {@const CatIcon = categoryIcon(row.category)}
    <div class={cn("rounded-sm border border-border-subtle bg-surface-1 p-3", !c.accepted && !canManuallyQueue(c) && "opacity-55")}>
      <div class="flex items-start gap-2">
        {@render compareChoice(c, row.title)}
        <span class="mt-0.5 inline-flex shrink-0 text-text-muted" title={row.category ?? "Unknown type"} aria-label={row.category ?? "Unknown type"}>
          <CatIcon class="h-4 w-4" />
        </span>
        <div class="min-w-0 flex-1">
          <div class="flex flex-wrap items-center gap-2">
            <div class="min-w-0 flex-[1_1_10rem] text-sm font-medium text-text-primary [overflow-wrap:anywhere]">{row.title}</div>
            <Badge variant={protocolBadgeVariant(c.protocol)} class="shrink-0">{protocolLabel(c.protocol)}</Badge>
          </div>
          {#if row.category}<div class="mt-0.5 font-mono text-[0.62rem] text-text-muted">{row.category}</div>{/if}
          {#if !c.accepted && c.rejections.length > 0}
            <div class="mt-0.5 text-[0.7rem] text-warning-text">{rejectionText(c)}</div>
          {/if}
        </div>
      </div>
      <div class="mt-2 flex flex-wrap gap-x-4 gap-y-1 font-mono text-[0.7rem] text-text-muted">
        <span>{c.indexerName}</span>
        <span>{formatBytes(Number(c.sizeBytes))}</span>
        {#if c.seeders !== null}<span>{c.seeders} seeders</span>{/if}
        {#if c.publishedAt}<span>{published(c.publishedAt)}</span>{/if}
        <span>score {Number(c.score).toFixed(0)}</span>
      </div>
      <div class="mt-2">{@render releaseActions(c)}</div>
    </div>
  {/each}
  {#if remainingCount > 0}
    <div class="flex justify-center pt-1">
      <Button size="sm" variant="secondary" onclick={loadMore} aria-label={`Load ${nextPageCount} more releases`}>
        Load more
      </Button>
    </div>
  {/if}
</div>
{/if}
</div>

<style>
  .release-list {
    container-type: inline-size;
  }

  /* Cards by default; the fixed-column table needs ~56rem (40.5rem of fixed columns plus a readable
     title column) before it stops crushing the release title, so that is the switch point. */
  .release-table {
    display: none;
  }
  @container (min-width: 56rem) {
    .release-table {
      display: block;
    }
    .release-cards,
    .card-sort {
      display: none;
    }
  }
</style>
