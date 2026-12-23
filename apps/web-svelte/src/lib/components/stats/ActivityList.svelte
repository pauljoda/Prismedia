<script lang="ts">
  import { page } from "$app/state";
  import { untrack } from "svelte";
  import { BookOpen, Headphones, History, Loader2, Play, RotateCcw, X } from "@lucide/svelte";
  import { Button, Progress, SearchInput, Select } from "@prismedia/ui-svelte";
  import { fetchEntity, fetchEntityShelf, fetchEntityThumbnails, type EntityCard } from "$lib/api/entities";
  import { getConsumptionHistory } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { ENTITY_LIST_SORT, ENTITY_LIST_STATUS, ENTITY_SORT_DIRECTION } from "$lib/api/generated/codes";
  import type { ConsumptionStatisticsEvent, ConsumptionHistoryResponse } from "$lib/api/generated/model";
  import {
    CONSUMPTION_EVENT_KIND, ENTITY_ENGAGEMENT_MODE, ENTITY_KIND, ENTITY_KIND_DEFINITIONS, ENTITY_KINDS, labelForEntityKind,
    displayNameForEntityKind, resolveEntityHref,
  } from "$lib/entities/entity-codes";
  import { entityPaper } from "$lib/entities/entity-paper";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";
  import { resolveShelfHrefs } from "$lib/entities/entity-route-resolver";
  import { describeActivity } from "$lib/entities/home-activity";
  import { resumeFromHome } from "$lib/entities/home-resume";
  import { calendarDay, dayHeading, changeContinueVisibility } from "$lib/stats/personal-activity";
  import { formatDuration } from "$lib/utils/format";
  import ContinueMenu from "./ContinueMenu.svelte";

  let { history, hideNsfw }: { history: boolean; hideNsfw: boolean } = $props();
  interface Row {
    key: string;
    id: string;
    title: string;
    kind: string;
    cover?: string | null;
    href?: string;
    event?: ConsumptionStatisticsEvent;
    item?: EntityCard;
  }

  const all = "all";
  const kinds = [{ value: all, label: "All media" }, ...ENTITY_KINDS
    .filter(kind => ENTITY_KIND_DEFINITIONS[kind].engagementMode !== ENTITY_ENGAGEMENT_MODE.none)
    .map(value => ({ value, label: labelForEntityKind(value) })).sort((a, b) => a.label.localeCompare(b.label))];
  const events = [
    { value: all, label: "All events" },
    { value: CONSUMPTION_EVENT_KIND.accessed, label: "Opened" },
    { value: CONSUMPTION_EVENT_KIND.completed, label: "Completed" },
    { value: CONSUMPTION_EVENT_KIND.skipped, label: "Skipped" },
  ];
  const visibility = [{ value: "active", label: "In progress" }, { value: "dismissed", label: "Dismissed" }];
  const time = new Intl.DateTimeFormat(undefined, { hour: "numeric", minute: "2-digit" });
  const date = new Intl.DateTimeFormat(undefined, { dateStyle: "medium" });
  const params = untrack(() => page.url.searchParams);
  const start = Date.parse(params.get("from") ?? "");
  const end = Date.parse(params.get("to") ?? "");
  const limit = 30;
  let restricted = $state(untrack(() => history && start < end));
  let query = $state("");
  let kind = $state(kinds.find(option => option.value === params.get("kind"))?.value ?? all);
  let eventKind = $state(untrack(() => history ? events.find(option => option.value === params.get("eventKind"))?.value ?? all : all));
  let visible = $state(visibility[0].value);
  const dismissed = $derived(visible === visibility[1].value);
  let rows = $state.raw<Row[]>([]);
  let cursor = $state<string | null>(null);
  let loading = $state(true);
  let error = $state("");
  let actionError = $state("");
  let busy = $state("");
  let revision = $state(0);
  let controller: AbortController;

  const filters = $derived({
    search: query.trim() || undefined,
    media: kind === all ? undefined : kind,
    event: eventKind === all ? undefined : eventKind,
    from: restricted ? new Date(start).toISOString() : undefined,
    to: restricted ? new Date(end).toISOString() : undefined,
    dismissed,
  });

  const groups = $derived.by(() => {
    const result = new Map<string, Row[]>();
    for (const row of rows) {
      const key = row.event ? calendarDay(new Date(row.event.occurredAt)) : "";
      const group = result.get(key);
      if (group) group.push(row);
      else result.set(key, [row]);
    }
    return result;
  });

  $effect(() => {
    // A new query owns its entire cursor chain. Ignore late thumbnail and page responses.
    const input = filters;
    void revision;
    const current = new AbortController();
    controller = current;
    rows = [];
    cursor = null;
    error = "";
    actionError = "";
    loading = true;
    const timer = setTimeout(() => void load(null), input.search ? 220 : 0);
    return () => {
      clearTimeout(timer);
      current.abort();
    };
  });

  async function load(after: string | null) {
    const { signal } = controller;
    const { search: q, media, event: eventKind, from, to } = filters;
    const options = { hideNsfw, signal };
    loading = true;
    error = "";
    try {
      let items: EntityCard[];
      let entries: ConsumptionStatisticsEvent[] | undefined;
      let next: string | null;
      if (history) {
        const offset = Number(after);
        const result = unwrapGenerated<ConsumptionHistoryResponse>(
          await getConsumptionHistory({
            offset, limit, q, hideNsfw, kind: media, eventKind, from, to,
          }, { signal }), "Could not load history.");
        entries = result.items;
        next = result.hasMore ? String(offset + entries.length) : null;
        items = await fetchEntityThumbnails(entries.map(event => event.entityId), options).catch(() => []);
      } else {
        const shelf = await fetchEntityShelf({
          status: ENTITY_LIST_STATUS.inProgress, sort: ENTITY_LIST_SORT.lastActive,
          sortDirection: ENTITY_SORT_DIRECTION.descending, query: q, kind: media,
          dismissed, hideNsfw, limit, cursor: after ?? undefined,
        }, { signal });
        next = shelf.nextCursor;
        items = shelf.items;
      }
      if (signal.aborted) return;
      const hrefs = await resolveShelfHrefs(items, hideNsfw);
      if (signal.aborted) return;
      const byId = new Map(items.map(item => [item.id, item]));
      const batch: Row[] = entries ? entries.map(event => {
        const id = event.entityId;
        const item = byId.get(id);
        return {
          key: event.id, id, item, event, kind: event.entityKind, title: event.entityTitle,
          cover: item?.coverThumbUrl ?? item?.coverUrl ?? event.coverUrl,
          href: hrefs.get(id) ?? resolveEntityHref(event.entityKind, id),
        };
      }) : items.map(item => ({
        key: item.id, id: item.id, item, kind: item.kind, title: item.title,
        cover: item.coverThumbUrl ?? item.coverUrl, href: hrefs.get(item.id),
      }));
      const seen = new Set(rows.map(row => row.key));
      rows = [...rows, ...batch.filter(row => !seen.has(row.key))];
      cursor = next;
    } catch (err) {
      if (!signal.aborted) error = err instanceof Error ? err.message : "Could not load your activity.";
    } finally {
      if (!signal.aborted) loading = false;
    }
  }

  async function open(row: Row) {
    const { item, href } = row;
    if (busy || !item) return;
    const { signal } = controller;
    busy = row.key;
    actionError = "";
    try {
      if (dismissed) {
        await changeContinueVisibility(item, false, hideNsfw);
        revision++;
      } else if (href) {
        const detail = item.kind === ENTITY_KIND.book ? await fetchEntity(item.id, { hideNsfw, signal }) : null;
        if (!signal.aborted) await resumeFromHome(item, href, detail);
      }
    } catch (err) {
      if (!signal.aborted) actionError = err instanceof Error ? err.message : "Could not open this title.";
    } finally {
      busy = "";
    }
  }

  function actionLabel(item: EntityCard | undefined, activity: ReturnType<typeof describeActivity> | null) {
    if (dismissed) return "Restore";
    const current = activity?.listening ? item?.listeningProgress ?? item?.progress : item?.progress;
    if (!history || (Number(current) > 0 && Number(current) < 1) || (!Number(current) && Number(item?.resumeSeconds))) return "Resume";
    if (Number(current) >= 1) return activity?.reading ? "Read again" : "Play again";
    return activity?.reading ? "Read" : activity?.listening ? "Listen" : "Play";
  }
</script>

<div class="filters">
  <SearchInput bind:value={query} ariaLabel={history ? "Search history" : "Search Continue"}
    placeholder={history ? "Search history" : "Search Continue"} {loading} />
  <Select options={kinds} bind:value={kind} ariaLabel="Media type" />
  {#if history}
    <Select options={events} bind:value={eventKind} ariaLabel="Event type" />
  {:else}
    <Select options={visibility} bind:value={visible} ariaLabel="Continue list" />
  {/if}
</div>
{#if history && restricted}
  <Button size="sm" variant="outline" onclick={() => restricted = false}>
    {date.formatRange(new Date(start), new Date(end - 1))}<X />
  </Button>
{/if}
{#if actionError}<p role="alert" class="text-sm text-error-text">{actionError}</p>{/if}
{#if !history}
  <p class="text-sm text-text-muted">{dismissed
    ? "Restore a title to put it back on Home."
    : "Dismissing a title keeps your place and history."}</p>
{/if}
{#each groups as [day, entries] (day)}
  <section class="surface-panel">
    {#if day}
      <h2 class="flex flex-wrap items-baseline gap-x-3 px-4 py-3 font-heading font-semibold">
        {dayHeading(day)}
        <span class="tabular-nums text-xs font-normal text-text-muted">{entries.length} {entries.length === 1 ? "event" : "events"}</span>
      </h2>
    {/if}
    {#each entries as row (row.key)}
      {@const Icon = entityKindIcon(row.kind)}
      {@const activity = row.item && row.href ? describeActivity({ item: row.item, href: row.href }) : null}
      {@const action = actionLabel(row.item, activity)}
      <div class="entry" style:--family={entityPaper(row.kind).bright}>
        <svelte:element this={row.href ? "a" : "div"} href={row.href} class="title-link">
          <span class="cover">
            {#if row.cover}<img src={row.cover} alt="" loading="lazy" />{:else}<Icon class="size-5" />{/if}
          </span>
          <span class="copy">
            <strong>{row.title}</strong>
            <span class="meta"><Icon class="size-3.5 shrink-0 text-[var(--family)]" />{displayNameForEntityKind(row.kind)}
              {#if row.event}
                {@const event = row.event}
                {@const at = event.kind !== CONSUMPTION_EVENT_KIND.completed ? formatDuration(Number(event.positionSeconds)) : null}
                <span>· {events.find(option => option.value === event.kind)?.label}</span>
                {#if at}<span class="offset">· Position {at}</span>{/if}
                <time datetime={row.event.occurredAt}>{time.format(new Date(row.event.occurredAt))}</time>
              {:else if row.item?.subtitle}
                <span>· {row.item.subtitle}</span>
              {/if}
            </span>
          </span>
        </svelte:element>
        {#if !history && activity}
          <div class="position">
            {#if activity.percent}
              <span>{activity.secondary ? "Read · " : ""}{activity.percent}%{activity.position && !activity.position.includes("%") ? " · " + activity.position : ""}</span>
              <Progress value={activity.percent} aria-label="Progress" />
            {:else}
              <span>{activity.position ?? "In progress"}</span>
            {/if}
            {#if activity.secondary}
              <span>Listening · {activity.secondary}%</span>
              <Progress value={activity.secondary} aria-label="Listening progress" />
            {/if}
          </div>
        {/if}
        <div class="actions">
          {#if dismissed || (activity && !activity.detailsOnly)}
            <Button variant="outline" disabled={!!busy} onclick={() => open(row)} aria-label={action + " " + row.title} title={action}>
              {#if busy === row.key}<Loader2 class="animate-spin" />
              {:else if dismissed}<RotateCcw />
              {:else if activity?.reading}<BookOpen />
              {:else if activity?.listening}<Headphones />
              {:else}<Play />{/if}
              <span class="action-title">{action}</span>
            </Button>
          {/if}
          {#if row.item && !history && !dismissed}
            <ContinueMenu item={row.item} href={row.href} {hideNsfw} canComplete={!!activity && !activity.detailsOnly}
              onChange={() => revision++} onError={message => actionError = message} />
          {/if}
        </div>
      </div>
    {/each}
  </section>
{:else}
  {#if !loading && !error}
    <div class="surface-panel grid min-h-52 place-content-center justify-items-center gap-3 px-4 text-center">
      <History class="size-6 text-text-muted" />
      {#if query || restricted || kind !== all || eventKind !== all}
        <p>No matching activity</p>
        <Button variant="outline" onclick={() => { query = ""; restricted = false; kind = eventKind = all; }}>Clear filters</Button>
      {:else}
        <p>{history ? "Your history will appear here as you watch, read and listen." : dismissed ? "No dismissed titles" : "You’re all caught up."}</p>
      {/if}
    </div>
  {/if}
{/each}
<div class="flex flex-wrap items-center justify-center gap-3">
  {#if loading}
    <Loader2 class="size-5 animate-spin" /><span class="sr-only">Loading activity</span>
  {:else if error}
    <span role="alert" class="text-sm text-error-text">{error}</span>
    <Button variant="outline" onclick={() => load(cursor)}>Retry</Button>
  {:else if cursor}
    <Button variant="outline" onclick={() => load(cursor)}>Load more</Button>
  {/if}
</div>

<style>
  .filters { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: .625rem; }
  .filters :global(> :first-child) { grid-column: 1 / -1; }
  .surface-panel { container-type: inline-size; }
  .entry { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .5rem; align-items: center; padding: .875rem 1rem; }
  .entry + .entry, h2 + .entry { border-top: 1px solid var(--color-border-subtle); }
  .title-link { display: flex; align-items: center; gap: .875rem; min-width: 0; }
  a.title-link:hover strong { text-decoration: underline; }
  .cover { flex: none; width: 3rem; height: 4rem; display: grid; place-items: center; }
  .cover img { width: 100%; height: 100%; min-height: 0; object-fit: contain; border-radius: var(--radius-xs); }
  .copy { flex: 1; min-width: 0; overflow-wrap: anywhere; }
  .copy strong { display: block; font: 600 1rem/1.3 var(--font-heading); }
  .meta { display: flex; flex-wrap: wrap; gap: .25rem .4rem; align-items: center; color: var(--color-text-muted); margin-top: .3rem; font-size: 0.75rem; }
  .meta time { font: var(--text-caption) var(--font-body); color: var(--color-text-secondary); }
  .position { grid-column: 1 / -1; display: grid; gap: .375rem; color: var(--color-text-secondary); font: var(--text-caption) var(--font-body); }
  .actions { display: flex; gap: .375rem; grid-column: 2; grid-row: 1; align-items: center; }
  @container (max-width: 33rem) {
    .entry { padding: .75rem; }
    .title-link { gap: .625rem; }
    .cover { width: 2.5rem; height: 3.5rem; }
    .actions :global(button) { aspect-ratio: 1; padding: 0; }
    .action-title { display: none; }
  }
  @container (max-width: 39.99rem) {
    .offset { display: none; }
    .meta time { flex-basis: 100%; }
  }
  @container (min-width: 40rem) {
    .entry { grid-template-columns: minmax(0, 1fr) minmax(10rem, 28%) auto; gap: 1.5rem; }
    .position { grid-column: 2; }
    .actions { grid-column: 3; }
    .entry:not(:has(.position)) .title-link { grid-column: span 2; }
    .meta time { margin-left: auto; align-self: center; }
    .action-title { min-width: 4.5rem; }
  }
  @media (min-width: 52rem) {
    .filters { grid-template-columns: minmax(0, 1fr) repeat(2, minmax(8rem, 19%)); }
    .filters :global(> :first-child) { grid-column: auto; }
  }
</style>
