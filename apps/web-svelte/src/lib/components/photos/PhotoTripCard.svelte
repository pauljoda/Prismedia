<script lang="ts">
  import { Images, Pencil, X } from "@lucide/svelte";
  import { Badge, Button } from "@prismedia/ui-svelte";
  import type { PhotoTrip } from "$lib/api/photo-map";
  import { elementSize } from "$lib/hooks/element-size.svelte";
  import { formatDays, mapHref, routeLine } from "$lib/photos/photo-places";
  import PhotoCover from "./PhotoCover.svelte";

  /** A suggested album: a trip that has none yet, with its route and some of its photos. */
  interface Props {
    disabled: boolean;
    onDismiss: () => void;
    onMakeAlbum: () => void;
    onRename: () => void;
    trip: PhotoTrip;
  }

  let { disabled, onDismiss, onMakeAlbum, onRename, trip }: Props = $props();

  const GAP = 3;
  const HEIGHT = 168;
  /** Part of the width that shows the route. */
  const ROUTE_SHARE = 0.4;
  const ROUTE_MARGIN = 22;

  const size = elementSize();

  const routeWidth = $derived(trip.stops.length > 1 ? Math.round(size.width * ROUTE_SHARE) : 0);
  const covers = $derived(trip.covers.slice(0, trip.covers.length >= 4 ? 4 : 2));
  const coverWidth = $derived((size.width - routeWidth - (covers.length > 1 ? GAP : 0)) / Math.min(2, Math.max(1, covers.length)));
  const coverHeight = $derived(covers.length === 4 ? (HEIGHT - GAP) / 2 : HEIGHT);

  /** The stops inside the route's picture, as large as it allows. */
  const route = $derived.by(() => {
    if (routeWidth === 0) return [];
    const line = routeLine(trip.stops);
    const [west, east] = extent(line.map(([longitude]) => longitude));
    const [south, north] = extent(line.map(([, latitude]) => latitude));
    // A degree of longitude gets shorter towards the poles.
    const narrowing = Math.cos(((south + north) / 2) * (Math.PI / 180));
    const scale = Math.min(
      (routeWidth - 2 * ROUTE_MARGIN) / Math.max((east - west) * narrowing, 1e-6),
      (HEIGHT - 2 * ROUTE_MARGIN) / Math.max(north - south, 1e-6),
    );
    return line.map(([longitude, latitude]) => ({
      x: routeWidth / 2 + (longitude - (west + east) / 2) * narrowing * scale,
      y: HEIGHT / 2 - (latitude - (south + north) / 2) * scale,
    }));
  });

  function extent(values: number[]): [number, number] {
    return [Math.min(...values), Math.max(...values)];
  }
</script>

<article class="trip">
  <a class="pictures" href={mapHref(trip.days)} aria-label={`${trip.name} on the map`} style:height={`${HEIGHT}px`} use:size.attach>
    {#if size.width > 0}
      {#if routeWidth > 0}
        <svg width={routeWidth} height={HEIGHT} aria-hidden="true">
          <polyline points={route.map(({ x, y }) => `${x},${y}`).join(" ")} />
          {#each route as { x, y }, index (index)}<circle cx={x} cy={y} r="4.5" />{/each}
        </svg>
      {/if}
      <span class="covers" aria-hidden="true">
        {#each covers as photo (photo.id)}
          <span style:width={`${coverWidth}px`} style:height={`${coverHeight}px`}>
            <PhotoCover label="" {photo} width={coverWidth} height={coverHeight} />
          </span>
        {/each}
      </span>
      <Badge variant="secondary" class="suggestion">Suggestion</Badge>
    {/if}
  </a>
  <div class="about">
    <div class="text">
      <h3><span>{trip.name}</span><span class="count">{trip.count.toLocaleString()}</span></h3>
      <p>{formatDays(trip.days)}</p>
    </div>
    <Button variant="ghost" size="icon-sm" {disabled} aria-label={`Rename ${trip.name}`} title="Rename" onclick={onRename}>
      <Pencil class="size-4" />
    </Button>
  </div>
  <div class="actions">
    <Button variant="secondary" size="sm" {disabled} onclick={onMakeAlbum}><Images class="size-3.5" />Make album</Button>
    <Button variant="ghost" size="sm" {disabled} aria-label={`Dismiss ${trip.name}`} onclick={onDismiss}><X class="size-3.5" />Dismiss</Button>
  </div>
</article>

<style>
  .trip {
    min-width: 0;
    overflow: hidden;
    border: 1px dashed var(--color-border-default);
    border-radius: var(--radius-lg, 14px);
  }

  .pictures {
    position: relative;
    isolation: isolate;
    display: flex;
    overflow: hidden;
    transition: filter var(--duration-fast, 120ms);
  }

  .pictures:hover {
    filter: brightness(1.12);
  }

  svg {
    flex: none;
    background: #07090d;
  }

  polyline {
    fill: none;
    stroke: color-mix(in srgb, var(--entity-accent) 70%, #fff);
    stroke-linecap: round;
    stroke-linejoin: round;
    stroke-width: 2.5;
  }

  circle {
    fill: var(--color-text-primary);
    stroke: #07090d;
    stroke-width: 2;
  }

  .pictures :global(.suggestion) {
    position: absolute;
    z-index: 2;
    top: 0.6rem;
    right: 0.6rem;
  }

  .covers {
    display: flex;
    flex: 1 1 0;
    flex-wrap: wrap;
    align-content: space-between;
    justify-content: space-between;
    min-width: 0;
    background: var(--color-surface-1);
  }

  .covers > span {
    overflow: hidden;
  }

  .covers :global(.entity-thumbnail) {
    height: 100%;
  }

  .about {
    display: flex;
    align-items: center;
    gap: 0.4rem;
    padding: 0.75rem 0.6rem 0 0.9rem;
  }

  .actions {
    display: flex;
    gap: 0.4rem;
    padding: 0.7rem 0.9rem 0.85rem;
  }

  .text {
    display: grid;
    flex: 1 1 0;
    gap: 0.3rem;
    min-width: 0;
  }

  h3,
  p {
    margin: 0;
    line-height: 1.25;
  }

  h3 > :first-child,
  p {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  h3 {
    display: flex;
    align-items: baseline;
    gap: 0.5rem;
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 0.95rem;
    font-weight: 600;
  }

  p {
    color: var(--color-text-muted);
    font-size: 0.85rem;
  }

  .count {
    color: var(--color-text-muted);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.75rem;
    font-weight: 400;
  }
</style>
