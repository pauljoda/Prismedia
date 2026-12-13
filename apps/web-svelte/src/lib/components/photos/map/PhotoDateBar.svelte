<script lang="ts">
  import { CalendarRange, ChevronDown } from "@lucide/svelte";
  import { Button, buttonVariants, Popover } from "@prismedia/ui-svelte";
  import type { DayRange, PhotoMapDay } from "$lib/api/photo-map";
  import { DateField } from "$lib/components/forms";
  import { formatDays } from "$lib/photos/photo-places";
  import PhotoDayBars from "./PhotoDayBars.svelte";

  /** Chooses the days whose photos the map shows. On phones everything opens from one button. */
  interface Props {
    chosen: DayRange | null;
    compact: boolean;
    days: PhotoMapDay[];
    onChoose: (days: DayRange | null) => void;
  }

  let { chosen, compact, days, onChoose }: Props = $props();

  let open = $state(false);
  let from = $state("");
  let to = $state("");

  const label = $derived(chosen ? formatDays(chosen) : "All time");

  $effect(() => {
    if (!open) return;
    from = chosen?.from ?? days[0]?.date ?? "";
    to = chosen?.to ?? days[days.length - 1]?.date ?? "";
  });

  function choose(range: DayRange | null) {
    open = false;
    onChoose(range);
  }
</script>

{#if compact}
  {@render typed()}
{:else}
  <div class="date-bar">
    <div class="date-row">
      {@render typed()}
      {#if chosen}<Button variant="ghost" size="xs" onclick={() => choose(null)}>All time</Button>{/if}
    </div>
    <PhotoDayBars {chosen} {days} onChoose={choose} />
  </div>
{/if}

{#snippet typed()}
  <Popover.Root bind:open>
    <Popover.Trigger
      class={compact ? `${buttonVariants({ variant: "outline", size: "sm" })} map-control` : buttonVariants({ variant: "ghost", size: "xs" })}
    >
      {#if compact}<CalendarRange class="size-3.5" />{/if}
      {label}
      <ChevronDown class="size-3.5" />
    </Popover.Trigger>
    <Popover.Content align="start" aria-label="Dates">
      {#if compact}<PhotoDayBars {chosen} {days} onChoose={choose} />{/if}
      <form
        class="date-form"
        onsubmit={(event) => {
          event.preventDefault();
          if (from && to) choose(from <= to ? { from, to } : { from: to, to: from });
        }}
      >
        <DateField label="From" value={from} onChange={(value) => (from = value)} />
        <DateField label="To" value={to} onChange={(value) => (to = value)} />
        <div class="date-actions">
          {#if chosen}<Button variant="ghost" size="sm" onclick={() => choose(null)}>All time</Button>{/if}
          <Button type="submit" size="sm">Show</Button>
        </div>
      </form>
    </Popover.Content>
  </Popover.Root>
{/snippet}

<style>
  .date-bar {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    gap: 0.45rem;
    padding: 0.6rem 0.9rem;
    border: 1px solid var(--color-border-default);
    border-radius: var(--radius-lg, 14px);
    background: rgb(18 18 20 / 0.88);
  }

  .date-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.6rem;
    margin-inline: -0.4rem;
  }

  .date-form {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 0.75rem;
  }

  .date-actions {
    display: flex;
    grid-column: 1 / -1;
    justify-content: flex-end;
    gap: 0.4rem;
  }
</style>
