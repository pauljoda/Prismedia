<script lang="ts">
  import { Bell, BellPlus, CalendarClock, CircleCheck, ClipboardList } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import { ACQUISITION_STATUS } from "$lib/api/generated/codes";
  import type { ReleaseCalendarEvent } from "$lib/api/generated/model";
  import { parseLocalDate, releaseCalendarEventHref, releaseCalendarEventTitle, releaseDateLabel } from "$lib/calendar/release-calendar";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { displayNameForEntityKind } from "$lib/entities/entity-codes";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";
  import { acquisitionStatusDisplay } from "$lib/requests/acquisition-status-display";

  let { event, onInspect, onMonitor, pending, monitorError }: {
    event: ReleaseCalendarEvent;
    onInspect: (event: ReleaseCalendarEvent) => void;
    onMonitor: (id: string) => void;
    pending: boolean;
    monitorError?: string;
  } = $props();

  const href = $derived(releaseCalendarEventHref(event));
  const title = $derived(releaseCalendarEventTitle(event));
  const KindIcon = $derived(entityKindIcon(event.kind));
  const status = $derived(event.acquisitionStatus ? acquisitionStatusDisplay(event.acquisitionStatus) : null);
  const awaitingSearch = $derived(event.acquisitionStatus === ACQUISITION_STATUS.waitingForRelease ||
    event.acquisitionStatus === ACQUISITION_STATUS.manualSearchRequired ||
    event.acquisitionStatus === ACQUISITION_STATUS.pending);
  const canMonitor = $derived(!event.monitorId && !event.hasSourceMedia && awaitingSearch);
  const gate = $derived(!event.isSearchGate || event.hasSourceMedia || (status && !awaitingSearch) ? null
    : event.isSearchEligible ? "Search ready"
    : event.searchNotBefore ? `Search from ${parseLocalDate(event.searchNotBefore).toLocaleDateString(undefined, {
      month: "short", day: "numeric", year: "numeric",
    })}` : "Search date pending");
</script>

<article class="@container/release">
  <div class="flex items-start gap-3 py-3 @[32rem]/release:items-center">
    <a {href} class="group flex min-w-0 flex-1 items-start gap-3 rounded-sm focus-visible:ring-1 focus-visible:ring-ring @[32rem]/release:items-center">
      <span class="relative grid h-20 w-14 shrink-0 place-items-center overflow-hidden rounded-sm bg-surface-2 text-text-muted @[32rem]/release:h-24 @[32rem]/release:w-16">
        <KindIcon class="size-5" aria-hidden="true" />
        {#if event.posterUrl}
          {#key event.posterUrl}
            <img src={event.posterUrl} loading="lazy" alt="" class="absolute inset-0 h-full w-full object-cover" onerror={(e) => e.currentTarget.setAttribute("hidden", "")} />
          {/key}
        {/if}
      </span>
      <span class="flex min-w-0 flex-col gap-1">
        <span class="flex flex-wrap items-center gap-x-1.5 gap-y-1 text-caption text-text-secondary">
          <span style:color={entityAccentForKind(event.kind).primary}><KindIcon class="size-icon-sm" aria-hidden="true" /></span>
          {displayNameForEntityKind(event.kind)} · {releaseDateLabel(event.dateType)}
        </span>
        <span {title} class="font-heading text-sm font-semibold leading-snug text-text-primary [overflow-wrap:anywhere] group-hover:underline @[32rem]/release:text-base">{title}</span>
        <span class="flex flex-wrap gap-x-3 gap-y-1 text-caption text-text-secondary">
          {#if event.hasSourceMedia}
            <span class="inline-flex items-center gap-1"><CircleCheck class="size-icon-sm" />In library</span>
          {/if}
          {#if status && !(event.hasSourceMedia && event.acquisitionStatus === ACQUISITION_STATUS.imported)}
            {@const StatusIcon = status.icon}
            <span class="inline-flex items-center gap-1"><StatusIcon class="size-icon-sm" />{status.label}</span>
          {/if}
          {#if event.monitorId}
            <span class="inline-flex items-center gap-1"><Bell class="size-icon-sm" />Monitored</span>
          {/if}
          {#if gate}
            <span class="inline-flex items-center gap-1"><CalendarClock class="size-icon-sm" />{gate}</span>
          {/if}
        </span>
      </span>
    </a>
    {#if event.acquisitionId}
      {@const acquisitionId = event.acquisitionId}
      <div class="flex shrink-0 flex-col gap-2 @[32rem]/release:flex-row">
        {#if canMonitor}
          <Button variant="secondary" size="sm" class="w-control-sm px-0 @[32rem]/release:w-auto @[32rem]/release:px-control-pad"
            title="Monitor request" aria-label={`Monitor ${title}`} disabled={pending} onclick={() => onMonitor(acquisitionId)}>
            <BellPlus /><span class="hidden @[32rem]/release:inline">Monitor</span>
          </Button>
        {/if}
        <Button variant="secondary" size="sm" class="w-control-sm px-0 @[32rem]/release:w-auto @[32rem]/release:px-control-pad"
          title="Request details" aria-label={`Request details for ${title}`} onclick={() => onInspect(event)}>
          <ClipboardList /><span class="hidden @[32rem]/release:inline">Request details</span>
        </Button>
      </div>
    {/if}
  </div>
  {#if monitorError}
    <p role="alert" class="mb-3 text-sm text-error-text">{monitorError}</p>
  {/if}
</article>
