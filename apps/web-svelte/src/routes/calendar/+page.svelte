<script lang="ts">
  import { CalendarClock, CalendarDays, ChevronLeft, ChevronRight, Loader2, X } from "@lucide/svelte";
  import { Button, Dialog, SearchInput, Select, cn, type SelectOption } from "@prismedia/ui-svelte";
  import type { EntityDateTypeCode, EntityKindCode } from "$lib/api/generated/codes";
  import type { ReleaseCalendarEvent } from "$lib/api/generated/model";
  import { startMonitor } from "$lib/api/monitors";
  import ManagePageHeader from "$lib/components/manage/ManagePageHeader.svelte";
  import AcquisitionPanel from "$lib/components/acquisitions/AcquisitionPanel.svelte";
  import ReleaseRow from "./ReleaseRow.svelte";
  import { fetchReleaseCalendar } from "$lib/api/release-calendar";
  import {
    calendarDayEventSlice,
    CALENDAR_VIEWS,
    type CalendarView,
    groupReleases,
    localDateKey,
    releaseCalendarRange,
    shiftCalendarRange,
    parseLocalDate,
    releaseCalendarEventTitle,
    releaseDateLabel,
  } from "$lib/calendar/release-calendar";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { labelForEntityKind } from "$lib/entities/entity-codes";
  import { useNsfw } from "$lib/nsfw/store.svelte";

  const ALL = "all" as const;
  const WEEKDAYS = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
  const monthFormatter = new Intl.DateTimeFormat(undefined, { month: "long", year: "numeric" });
  const agendaFormatter = new Intl.DateTimeFormat(undefined, { weekday: "long", month: "long", day: "numeric" });
  const periodFormatter = new Intl.DateTimeFormat(undefined, { month: "short", day: "numeric", year: "numeric" });
  const nsfw = useNsfw();
  let today = $state(new Date());
  const todayKey = $derived(localDateKey(today));
  let anchor = $state(new Date());
  let view = $state<CalendarView>(CALENDAR_VIEWS.month);
  let selectedDay = $state<string | null | undefined>();
  let request = $state.raw<ReleaseCalendarEvent | null>(null);
  let pending = $state<Record<string, boolean>>({});
  let monitorErrors = $state<Record<string, string>>({});
  let refresh = $state(0);
  let events = $state.raw<ReleaseCalendarEvent[]>([]);
  let loading = $state(true);
  let error = $state<string | null>(null);
  let kindFilter = $state<typeof ALL | EntityKindCode>(ALL);
  let dateFilter = $state<typeof ALL | EntityDateTypeCode>(ALL);
  let query = $state("");
  const term = $derived(query.trim().toLocaleLowerCase());
  let expandedDay = $state<string | null>(null);
  let requestSequence = 0;

  const month = $derived(view === CALENDAR_VIEWS.month);
  const upcoming = $derived(view === CALENDAR_VIEWS.upcoming);
  const range = $derived(releaseCalendarRange(view, anchor));
  const rangeTitle = $derived(month ? monthFormatter.format(anchor)
    : periodFormatter.formatRange(parseLocalDate(range.start), parseLocalDate(range.end)));
  const interval = $derived(month ? "month" : upcoming ? "30 days" : "week");
  const kindOptions = $derived.by((): SelectOption[] => [
    { value: ALL, label: "All media" },
    ...Array.from(new Set([...events.map((event) => event.kind), ...(kindFilter === ALL ? [] : [kindFilter])]))
      .sort((left, right) => labelForEntityKind(left).localeCompare(labelForEntityKind(right)))
      .map((kind) => ({ value: kind, label: labelForEntityKind(kind) })),
  ]);
  const dateOptions = $derived.by((): SelectOption[] => [
    { value: ALL, label: "All milestones" },
    ...Array.from(new Set([...events.map((event) => event.dateType), ...(dateFilter === ALL ? [] : [dateFilter])]))
      .sort((left, right) => releaseDateLabel(left).localeCompare(releaseDateLabel(right)))
      .map((type) => ({ value: type, label: releaseDateLabel(type) })),
  ]);
  const filteredEvents = $derived(
    events.filter((event) =>
      (kindFilter === ALL || event.kind === kindFilter)
      && (dateFilter === ALL || event.dateType === dateFilter)
      && (!term || releaseCalendarEventTitle(event).toLocaleLowerCase().includes(term))),
  );
  const groups = $derived(groupReleases(filteredEvents));
  const agendaDays = $derived(range.days.filter(day => groups.days.has(day)));
  // Undefined follows today on the current month. An explicit null keeps "All dates" selected.
  const focusDay = $derived(selectedDay === undefined && month && !term && kindFilter === ALL && dateFilter === ALL
    && todayKey.slice(0, 7) === localDateKey(anchor).slice(0, 7) ? todayKey : selectedDay);
  const selected = $derived(focusDay && groups.days.has(focusDay) ? focusDay : null);
  const visibleDays = $derived(selected ? [selected] : agendaDays);
  const expandedDayEvents = $derived(expandedDay ? groups.days.get(expandedDay) ?? [] : []);
  const uncertain = $derived([...groups.uncertain.entries()].sort(([a], [b]) => a.localeCompare(b)));

  $effect(() => {
    const start = range.start;
    const end = range.end;
    const hideNsfw = nsfw.mode === "off";
    void refresh;
    const sequence = ++requestSequence;
    const controller = new AbortController();
    events = [];
    expandedDay = null;
    request = null;
    monitorErrors = {};
    loading = true;
    error = null;

    void fetchReleaseCalendar(start, end, { hideNsfw, signal: controller.signal })
      .then((response) => {
        if (sequence !== requestSequence) return;
        events = response;
      })
      .catch((reason: unknown) => {
        if (controller.signal.aborted || sequence !== requestSequence) return;
        error = reason instanceof Error ? reason.message : "Failed to load the release calendar";
      })
      .finally(() => {
        if (sequence === requestSequence) loading = false;
      });

    return () => controller.abort();
  });

  function switchView(next: CalendarView) {
    if (next === view) return;
    if (next === CALENDAR_VIEWS.upcoming) {
      showToday();
    } else if (selected) {
      anchor = parseLocalDate(selected);
    }
    selectedDay = undefined;
    view = next;
  }

  function move(offset: number) {
    selectedDay = undefined;
    anchor = shiftCalendarRange(view, anchor, offset);
  }

  function showToday() {
    today = new Date();
    anchor = today;
    selectedDay = upcoming ? null : todayKey;
  }

  function closeRequest() {
    if (!request) return;
    request = null;
    refresh++;
  }

  async function monitor(id: string) {
    if (pending[id]) return;
    pending[id] = true;
    delete monitorErrors[id];
    try {
      const result = await startMonitor(id);
      events = events.map(event => event.acquisitionId === id ? { ...event, monitorId: result.id } : event);
    } catch (reason) {
      monitorErrors[id] = reason instanceof Error ? reason.message : "Could not start monitoring";
    } finally {
      delete pending[id];
    }
  }
</script>

<svelte:head>
  <title>Release Calendar · Prismedia</title>
</svelte:head>

<section class="@container space-y-4 pb-6">
  <ManagePageHeader title="Release Calendar" icon={CalendarDays} actionsClass="max-sm:w-full">
    {#snippet actions()}
      <div role="group" aria-label="Calendar view" class="surface-well flex w-full flex-wrap gap-1 p-1">
        {#each Object.values(CALENDAR_VIEWS) as tab}
          <Button size="sm" variant={view === tab ? "primary" : "ghost"} class="flex-1"
            aria-pressed={view === tab} onclick={() => switchView(tab)}>{tab}</Button>
        {/each}
      </div>
    {/snippet}
  </ManagePageHeader>
  <div class="flex flex-wrap items-center justify-between gap-3">
    <div class="flex flex-1 flex-wrap items-center justify-between gap-3 @[56rem]:justify-start">
      <h2 class="font-heading text-lg font-semibold tracking-tight text-text-primary">{rangeTitle}</h2>
      <div class="flex items-center gap-1">
        <Button variant="ghost" size="icon-sm" aria-label={`Previous ${interval}`} onclick={() => move(-1)}><ChevronLeft /></Button>
        <Button variant="secondary" size="sm" onclick={showToday}>Today</Button>
        <Button variant="ghost" size="icon-sm" aria-label={`Next ${interval}`} onclick={() => move(1)}><ChevronRight /></Button>
      </div>
    </div>
    <div class="grid w-full min-w-0 grid-cols-2 items-center gap-2 @[36rem]:grid-cols-[minmax(0,1.45fr)_minmax(0,1fr)_minmax(0,1.12fr)] @[60rem]:w-[58%]">
      <div class="col-span-2 min-w-0 @[36rem]:col-span-1">
        <SearchInput bind:value={query} ariaLabel="Search releases" placeholder="Search releases"
          oninput={() => selectedDay = null} onClear={() => selectedDay = null} />
      </div>
      <Select value={kindFilter} options={kindOptions} ariaLabel="Filter release calendar by media kind"
        onchange={(value) => { kindFilter = value as typeof kindFilter; selectedDay = null; }} />
      <Select value={dateFilter} options={dateOptions} ariaLabel="Filter release calendar by milestone"
        onchange={(value) => { dateFilter = value as typeof dateFilter; selectedDay = null; }} />
    </div>
  </div>
  {#if error}
    <div class="surface-panel flex items-center justify-between gap-3 px-3 py-2 text-sm text-error-text" role="alert">
      {error}
      <Button size="sm" variant="secondary" onclick={() => refresh++}>Retry</Button>
    </div>
  {:else if loading}
    <div class="flex min-h-56 items-center justify-center gap-2 text-sm text-text-secondary" role="status">
      <Loader2 class="size-4 animate-spin" />Loading calendar
    </div>
  {:else if !filteredEvents.length}
    <div class="surface-panel flex min-h-56 flex-col items-center justify-center gap-2 px-6 text-center" role="status">
      <CalendarClock class="size-6 text-text-muted" aria-hidden="true" />
      {#if term || kindFilter !== ALL || dateFilter !== ALL}
        <h3 class="font-heading text-base text-text-primary">No matching releases</h3>
        <Button variant="secondary" size="sm" onclick={() => {
          query = "";
          kindFilter = ALL;
          dateFilter = ALL;
        }}>Clear filters</Button>
      {:else}
        <h3 class="font-heading text-base text-text-primary">No releases {upcoming ? "in these 30 days" : `this ${interval}`}</h3>
      {/if}
    </div>
  {:else}
    <div class={cn("grid min-w-0 items-start gap-4", month && agendaDays.length && "@[60rem]:grid-cols-[minmax(0,2fr)_minmax(20rem,1fr)]")}>
      {#if !upcoming && agendaDays.length}
        <div class="surface-panel min-w-0 overflow-hidden">
          <div class="grid grid-cols-7 border-b border-border-subtle">
            {#each WEEKDAYS as weekday}
              <div class="py-2 text-center text-caption font-medium text-text-secondary @[44rem]:px-3 @[44rem]:text-left">{weekday}</div>
            {/each}
          </div>
          <div class="grid grid-cols-7 gap-px bg-border-subtle">
            {#each range.days as day (day)}
              {@const date = parseLocalDate(day)}
              {@const entries = groups.days.get(day) ?? []}
              {@const slice = calendarDayEventSlice(entries)}
              {@const dateLabel = agendaFormatter.format(date)}
              <div class={cn("flex min-w-0 flex-col bg-surface-1",
                month && date.getMonth() !== anchor.getMonth() && "bg-bg text-text-muted",
                selected === day && "bg-surface-2 ring-1 ring-inset ring-text-secondary")}>
                <Button variant="ghost" class="h-auto min-h-12 w-full flex-1 flex-col justify-start gap-1.5 rounded-none px-0 py-1.5 font-normal whitespace-normal disabled:opacity-100 @[44rem]:min-h-28 @[44rem]:items-start @[44rem]:px-2"
                  aria-current={day === todayKey ? "date" : undefined} aria-pressed={selected === day}
                  aria-label={`${dateLabel}, ${entries.length} ${entries.length === 1 ? "release" : "releases"}`}
                  disabled={!entries.length} onclick={() => selectedDay = day === selected ? null : day}>
                  <span class={cn("grid size-6 place-items-center rounded-sm text-label tabular-nums",
                    day === todayKey && "bg-primary font-semibold text-primary-foreground")}>{date.getDate()}</span>
                  <span class="flex w-full justify-center gap-0.5 @[44rem]:flex-col @[44rem]:gap-1.5">
                    {#each slice.visible as event}
                      <span class="flex min-w-0 items-baseline gap-1 text-left text-caption leading-tight text-text-primary">
                        <span class="size-1.5 shrink-0 rounded-full" style:background={entityAccentForKind(event.kind).primary}></span>
                        <span class="hidden [overflow-wrap:anywhere] @[44rem]:inline" title={releaseCalendarEventTitle(event)}>{event.grandparentTitle ?? releaseCalendarEventTitle(event)}</span>
                      </span>
                    {/each}
                  </span>
                </Button>
                {#if slice.hiddenCount}
                  <Button variant="ghost" size="xs" class="hidden w-full justify-start px-2 @[44rem]:flex"
                    aria-label={`Show all ${entries.length} events for ${dateLabel}`} onclick={() => expandedDay = day}>
                    +{slice.hiddenCount} more
                  </Button>
                {/if}
              </div>
            {/each}
          </div>
        </div>
      {/if}
      <section class="surface-panel @container/agenda min-w-0 overflow-hidden px-3 @[44rem]:px-4">
        <div class="flex flex-wrap items-center justify-between gap-2 border-b border-border-subtle py-3">
          <h2 class="flex items-baseline gap-2 font-heading text-base font-semibold text-text-primary">
            {selected ? agendaFormatter.format(parseLocalDate(selected)) : upcoming ? "Upcoming releases" : "Releases"}
            <span class="text-label font-normal text-text-muted">{selected ? groups.days.get(selected)?.length : filteredEvents.length}</span>
          </h2>
          {#if selected}
            <Button size="sm" variant="secondary" onclick={() => selectedDay = null}>All dates</Button>
          {/if}
        </div>
        {#each visibleDays as day (day)}
          {@render releaseGroup(selected ? null : agendaFormatter.format(parseLocalDate(day)), groups.days.get(day) ?? [])}
        {/each}
        {#if !selected}
          {#each uncertain as [period, entries] (period)}
            {@const yearOnly = period.length === 4}
            {@render releaseGroup(yearOnly ? period : monthFormatter.format(parseLocalDate(`${period}-01`)), entries, true)}
          {/each}
        {/if}
      </section>
    </div>
  {/if}
</section>

{#snippet releaseGroup(label: string | null, entries: ReleaseCalendarEvent[], partial = false)}
  <div class={cn("border-b border-border-subtle last:border-b-0", label && "@[42rem]/agenda:grid @[42rem]/agenda:grid-cols-[1fr_4fr] @[42rem]/agenda:gap-4")}>
    {#if label}
      <h3 class="pt-3 font-heading text-sm font-semibold text-text-secondary @[42rem]/agenda:py-5">
        {label}
        {#if partial}<span class="block text-caption font-normal text-text-muted">Date to be announced</span>{/if}
      </h3>
    {/if}
    <div class="min-w-0 divide-y divide-border-subtle">
      {#each entries as event}
        <ReleaseRow {event} onInspect={(entry) => { expandedDay = null; request = entry; }} onMonitor={monitor}
          pending={!!(event.acquisitionId && pending[event.acquisitionId])}
          monitorError={event.acquisitionId ? monitorErrors[event.acquisitionId] : undefined} />
      {/each}
    </div>
  </div>
{/snippet}

<Dialog open={expandedDay !== null || request !== null} onClose={() => { expandedDay = null; closeRequest(); }}
  ariaLabel={expandedDay ? `Release events for ${agendaFormatter.format(parseLocalDate(expandedDay))}` : "Request details"}
  class={cn("overflow-hidden", request ? "w-[min(94vw,60rem)]" : "w-[min(92vw,36rem)]")}>
  <div class="flex items-center justify-between gap-3 border-b border-border-subtle px-4 py-3">
    <div class="min-w-0">
      {#if request}<p class="text-caption text-text-secondary">Request details</p>{/if}
      <h2 class="font-heading text-base font-semibold text-text-primary [overflow-wrap:anywhere]">
        {#if request}
          {releaseCalendarEventTitle(request)}
        {:else if expandedDay}
          {agendaFormatter.format(parseLocalDate(expandedDay))}
        {/if}
      </h2>
    </div>
    <Button variant="ghost" size="icon" aria-label={request ? "Close request details" : "Close day events"}
      onclick={() => { expandedDay = null; closeRequest(); }}><X /></Button>
  </div>
  <div class="max-h-[75dvh] overflow-y-auto px-4">
    {#if request?.acquisitionId}
      <div class="py-4">
        {#key request.acquisitionId}
          <AcquisitionPanel acquisitionId={request.acquisitionId} onCancelled={closeRequest} onReset={closeRequest} />
        {/key}
      </div>
    {:else}
      {@render releaseGroup(null, expandedDayEvents)}
    {/if}
  </div>
</Dialog>
