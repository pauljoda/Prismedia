<script lang="ts">
  import { CalendarClock, CalendarDays, ChevronLeft, ChevronRight, Loader2, X } from "@lucide/svelte";
  import { Button, Dialog, SearchInput, Select, cn, type SelectOption } from "@prismedia/ui-svelte";
  import { ACQUISITION_STATUS, type EntityDateTypeCode, type EntityKindCode } from "$lib/api/generated/codes";
  import type { ReleaseCalendarEvent } from "$lib/api/generated/model";
  import { fetchReleaseCalendar } from "$lib/api/release-calendar";
  import {
    calendarDayEventSlice,
    monthGridRange,
    parseLocalDate,
    releaseCalendarEventHref,
    releaseCalendarEventTitle,
    releaseDateLabel,
  } from "$lib/calendar/release-calendar";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { labelForEntityKind } from "$lib/entities/entity-codes";
  import { acquisitionStatusLabel } from "$lib/requests/acquisition-status";
  import { useNsfw } from "$lib/nsfw/store.svelte";

  const ALL = "all" as const;
  const WEEKDAYS = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
  const monthFormatter = new Intl.DateTimeFormat(undefined, { month: "long", year: "numeric" });
  const agendaFormatter = new Intl.DateTimeFormat(undefined, { weekday: "long", month: "long", day: "numeric" });
  const shortDateFormatter = new Intl.DateTimeFormat(undefined, { month: "short", day: "numeric" });

  const nsfw = useNsfw();
  const today = new Date();
  const todayKey = [
    String(today.getFullYear()).padStart(4, "0"),
    String(today.getMonth() + 1).padStart(2, "0"),
    String(today.getDate()).padStart(2, "0"),
  ].join("-");

  let month = $state(new Date(today.getFullYear(), today.getMonth(), 1, 12));
  let events = $state.raw<ReleaseCalendarEvent[]>([]);
  let loading = $state(true);
  let error = $state<string | null>(null);
  let kindFilter = $state<typeof ALL | EntityKindCode>(ALL);
  let dateFilter = $state<typeof ALL | EntityDateTypeCode>(ALL);
  let query = $state("");
  const term = $derived(query.trim().toLocaleLowerCase());
  let expandedDay = $state<string | null>(null);
  let requestSequence = 0;

  const range = $derived(monthGridRange(month));
  const monthTitle = $derived(monthFormatter.format(month));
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
  const eventsByDate = $derived.by(() => {
    const grouped: Record<string, ReleaseCalendarEvent[]> = Object.create(null);
    for (const event of filteredEvents) {
      const dayEvents = grouped[event.date] ?? [];
      dayEvents.push(event);
      grouped[event.date] = dayEvents;
    }
    for (const dayEvents of Object.values(grouped)) {
      dayEvents.sort((left, right) => releaseCalendarEventTitle(left).localeCompare(releaseCalendarEventTitle(right))
        || left.title.localeCompare(right.title)
        || releaseDateLabel(left.dateType).localeCompare(releaseDateLabel(right.dateType)));
    }
    return grouped;
  });
  const agendaDays = $derived(range.days.filter((day) => (eventsByDate[day]?.length ?? 0) > 0));
  const expandedDayEvents = $derived(expandedDay ? eventsByDate[expandedDay] ?? [] : []);

  $effect(() => {
    const start = range.start;
    const end = range.end;
    const visibility = nsfw.mode;
    const sequence = ++requestSequence;
    const controller = new AbortController();
    events = [];
    expandedDay = null;
    loading = true;
    error = null;

    void fetchReleaseCalendar(start, end, { signal: controller.signal })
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

    void visibility;
    return () => controller.abort();
  });

  function moveMonth(offset: number): void {
    month = new Date(month.getFullYear(), month.getMonth() + offset, 1, 12);
  }

  function showToday(): void {
    const now = new Date();
    month = new Date(now.getFullYear(), now.getMonth(), 1, 12);
  }

  function isInMonth(day: string): boolean {
    const date = parseLocalDate(day);
    return date.getFullYear() === month.getFullYear() && date.getMonth() === month.getMonth();
  }

  function openDay(day: string): void {
    expandedDay = day;
  }

  function closeDay(): void {
    expandedDay = null;
  }

  function gateLabel(event: ReleaseCalendarEvent): string | null {
    if (!event.isSearchGate) return null;
    if (event.isSearchEligible) return "Search ready";
    if (event.searchNotBefore) return `Searches ${shortDateFormatter.format(parseLocalDate(event.searchNotBefore))}`;
    return "Search gate";
  }
</script>

<svelte:head>
  <title>Release Calendar · Prismedia</title>
</svelte:head>

<section class="@container space-y-3 pb-6">
  <header class="flex flex-col gap-3 border-l-2 border-[var(--color-material-spectrum-violet)] pl-3 @[52rem]:flex-row @[52rem]:items-center @[52rem]:justify-between">
    <div class="min-w-0">
      <h1 class="flex items-center gap-2 font-heading text-xl font-semibold tracking-tight text-text-primary">
        <CalendarDays class="h-5 w-5 text-text-muted" aria-hidden="true" />
        Release calendar
      </h1>
    </div>
    <div class="grid min-w-0 flex-1 grid-cols-2 items-center gap-2 @[36rem]:grid-cols-[minmax(0,2fr)_minmax(0,1fr)_minmax(0,1fr)]">
      <div class="col-span-2 min-w-0 @[36rem]:col-span-1">
        <SearchInput bind:value={query} ariaLabel="Search releases" placeholder="Search releases this month" />
      </div>
      <Select
        value={kindFilter}
        options={kindOptions}
        ariaLabel="Filter release calendar by media kind"
        onchange={(value) => (kindFilter = value as typeof kindFilter)}
      />
      <Select
        value={dateFilter}
        options={dateOptions}
        ariaLabel="Filter release calendar by milestone"
        onchange={(value) => (dateFilter = value as typeof dateFilter)}
      />
    </div>
  </header>

  {#if error}
    <div class="surface-panel border-l-2 border-error px-3 py-2 text-sm text-error-text" role="alert">
      {error}
    </div>
  {/if}

  <section class="surface-panel overflow-hidden">
    <div class="flex flex-wrap items-center justify-between gap-2 border-b border-border-subtle px-3 py-2.5">
      <div class="flex items-center gap-1">
        <Button variant="ghost" size="sm" aria-label="Previous month" onclick={() => moveMonth(-1)}>
          <ChevronLeft class="h-4 w-4" />
        </Button>
        <Button variant="ghost" size="sm" onclick={showToday}>Today</Button>
        <Button variant="ghost" size="sm" aria-label="Next month" onclick={() => moveMonth(1)}>
          <ChevronRight class="h-4 w-4" />
        </Button>
      </div>
      <div class="flex items-center gap-2">
        {#if loading}<Loader2 class="h-3.5 w-3.5 animate-spin text-text-muted" aria-label="Loading calendar" />{/if}
        <h2 class="font-heading text-base font-semibold text-text-primary">{monthTitle}</h2>
      </div>
    </div>

    {#if !loading && !error && !agendaDays.length}
      <div class="flex min-h-56 flex-col items-center justify-center gap-2 px-6 text-center" role="status">
        <CalendarClock class="h-6 w-6 text-text-muted" aria-hidden="true" />
        {#if term || kindFilter !== ALL || dateFilter !== ALL}
          <h3 class="font-heading text-base text-text-primary">No matching releases</h3>
          <Button variant="secondary" size="sm" onclick={() => {
            query = "";
            kindFilter = ALL;
            dateFilter = ALL;
          }}>Clear filters</Button>
        {:else}
          <h3 class="font-heading text-base text-text-primary">No release dates this month</h3>
        {/if}
      </div>
    {:else if !error}
      <div class="hidden grid-cols-7 border-b border-border-subtle bg-surface-1 @[48rem]:grid">
        {#each WEEKDAYS as weekday (weekday)}
          <div class="px-2 py-1.5 text-center text-[0.66rem] font-semibold uppercase tracking-[0.16em] text-text-muted">
            {weekday}
          </div>
        {/each}
      </div>

      <div class="hidden grid-cols-7 @[48rem]:grid">
        {#each range.days as day (day)}
          {@const dayEvents = eventsByDate[day] ?? []}
          {@const daySlice = calendarDayEventSlice(dayEvents)}
          {@const dayDate = parseLocalDate(day)}
          <div class={cn(
            "min-h-32 border-b border-r border-border-subtle p-1.5 last:border-r-0",
            !isInMonth(day) && "bg-surface-1/45",
            day === todayKey && "bg-surface-2/55 shadow-[inset_0_2px_0_var(--color-material-spectrum-violet)]",
          )}>
            <div class={cn(
              "mb-1 font-mono text-[0.68rem] text-text-secondary",
              !isInMonth(day) && "text-text-disabled",
            )}>
              {dayDate.getDate()}
            </div>
            <div class="space-y-1">
              {#each daySlice.visible as event (`${event.monitorId}:${event.dateType}:${event.date}`)}
                {@render eventRow(event, true)}
              {/each}
              {#if daySlice.hiddenCount > 0}
                <Button
                  variant="ghost"
                  size="sm"
                  class="h-6 w-full justify-start px-1.5 text-[0.65rem]"
                  aria-label={`Show all ${dayEvents.length} events for ${agendaFormatter.format(dayDate)}`}
                  onclick={() => openDay(day)}
                >
                  +{daySlice.hiddenCount} more
                </Button>
              {/if}
            </div>
          </div>
        {/each}
      </div>

      <div class="@[48rem]:hidden">
        {#each agendaDays as day (day)}
          <section class="border-b border-border-subtle last:border-b-0">
            <div class={cn(
              "sticky top-0 z-10 border-b border-border-subtle bg-surface-panel/95 px-3 py-2 backdrop-blur-sm",
              day === todayKey && "shadow-[inset_2px_0_0_var(--color-material-spectrum-violet)]",
            )}>
              <h3 class="text-xs font-semibold text-text-primary">{agendaFormatter.format(parseLocalDate(day))}</h3>
            </div>
            <div class="space-y-1.5 p-2">
              {#each eventsByDate[day] ?? [] as event (`${event.monitorId}:${event.dateType}:${event.date}`)}
                {@render eventRow(event, false)}
              {/each}
            </div>
          </section>
        {/each}
      </div>
    {/if}
  </section>
</section>

<Dialog
  open={expandedDay !== null}
  onClose={closeDay}
  ariaLabel={expandedDay ? `Release events for ${agendaFormatter.format(parseLocalDate(expandedDay))}` : "Release events"}
  class="w-[min(92vw,36rem)] overflow-hidden"
>
  <div class="flex items-start justify-between gap-3 border-b border-border-subtle px-4 py-3">
    <div class="min-w-0">
      <h2 class="font-heading text-base font-semibold text-text-primary">
        {expandedDay ? agendaFormatter.format(parseLocalDate(expandedDay)) : "Release events"}
      </h2>
      <p class="mt-0.5 text-xs text-text-muted">
        {expandedDayEvents.length} {expandedDayEvents.length === 1 ? "event" : "events"}
      </p>
    </div>
    <Button variant="ghost" size="icon" aria-label="Close day events" onclick={closeDay}>
      <X class="h-4 w-4" aria-hidden="true" />
    </Button>
  </div>
  <div class="max-h-[min(65dvh,36rem)] space-y-1.5 overflow-y-auto p-2">
    {#each expandedDayEvents as event (`${event.monitorId}:${event.dateType}:${event.date}`)}
      {@render eventRow(event, false)}
    {/each}
  </div>
</Dialog>

{#snippet eventRow(event: ReleaseCalendarEvent, compact: boolean)}
  {@const href = releaseCalendarEventHref(event)}
  {@const accent = entityAccentForKind(event.kind).primary}
  {@const gate = gateLabel(event)}
  {#if href}
    <a
      href={href}
      class={cn(
        "block min-w-0 border-l-2 border-border-subtle bg-surface-1 transition-colors hover:bg-surface-2 focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-border-accent",
        compact ? "px-1.5 py-1" : "px-3 py-2.5",
      )}
      style:border-left-color={accent}
    >
      {@render eventContent(event, compact, gate)}
    </a>
  {:else}
    <div
      class={cn("min-w-0 border-l-2 bg-surface-1", compact ? "px-1.5 py-1" : "px-3 py-2.5")}
      style:border-left-color={accent}
    >
      {@render eventContent(event, compact, gate)}
    </div>
  {/if}
{/snippet}

{#snippet eventContent(event: ReleaseCalendarEvent, compact: boolean, gate: string | null)}
  <div class="min-w-0">
    <div
      class={cn("[overflow-wrap:anywhere] font-medium text-text-primary", compact ? "text-[0.68rem]" : "text-sm")}
      title={releaseCalendarEventTitle(event)}
    >
      {releaseCalendarEventTitle(event)}
    </div>
    <div class={cn("mt-0.5 flex min-w-0 flex-wrap items-center gap-x-1.5 gap-y-0.5 text-text-muted", compact ? "text-[0.6rem]" : "text-[0.72rem]")}>
      <span>{releaseDateLabel(event.dateType)}</span>
      {#if !compact}<span>·</span><span>{labelForEntityKind(event.kind)}</span>{/if}
      {#if gate}
        <span>·</span>
        <span class={event.isSearchEligible ? "text-success-text" : "text-text-accent"}>{gate}</span>
      {/if}
      {#if event.acquisitionStatus === ACQUISITION_STATUS.waitingForRelease && !event.isSearchGate}
        <span>·</span><span>Monitored</span>
      {:else if !compact && event.acquisitionStatus && event.acquisitionStatus !== ACQUISITION_STATUS.waitingForRelease}
        <span>·</span><span>{acquisitionStatusLabel(event.acquisitionStatus)}</span>
      {/if}
    </div>
  </div>
{/snippet}
