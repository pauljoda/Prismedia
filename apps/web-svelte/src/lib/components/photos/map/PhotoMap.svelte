<script module lang="ts">
  /** The part of the world that is on screen. */
  export interface MapCamera {
    latitude: number;
    longitude: number;
    zoom: number;
  }
</script>

<script lang="ts">
  import "maplibre-gl/dist/maplibre-gl.css";
  import { Map as MapView, setWorkerUrl, type GeoJSONSource, type PaddingOptions } from "maplibre-gl";
  import workerUrl from "maplibre-gl/dist/maplibre-gl-worker.mjs?url";
  import { onMount, untrack } from "svelte";
  import type { MapArea, PhotoMapPlace, PhotoTrip } from "$lib/api/photo-map";
  import { mapStyle, TRIP_SOURCE } from "$lib/photos/map-style";
  import { contains, nearestLongitude, routeLine } from "$lib/photos/photo-places";
  import PhotoMapMarker from "./PhotoMapMarker.svelte";

  /** The map with one marker for each place and a line for each trip. */
  interface Props {
    /** Where the map starts. Without it, the first area passed to {@link fit} decides. */
    camera: MapCamera | null;
    compact: boolean;
    /** Space that other controls cover at each side. Places are brought into view beside them. */
    covered: Required<PaddingOptions>;
    onFailed: () => void;
    onSelect: (place: PhotoMapPlace) => void;
    /** Called when the map came to rest, with the zoom to group photos for and the area worth loading. */
    onSettle: (zoom: number, area: MapArea) => void;
    places: PhotoMapPlace[];
    selected: PhotoMapPlace | null;
    trips: PhotoTrip[];
  }

  let { camera = $bindable(), compact, covered, onFailed, onSelect, onSettle, places, selected, trips }: Props = $props();

  const MIN_ZOOM = -1;
  const MAX_ZOOM = 17;
  /** Closest the map goes by itself. Without streets, anything closer would show an empty surface. */
  const FIT_ZOOM = 11;
  /** Space kept around an area that is brought into view. */
  const MARGIN = 48;
  /** Markers are grouped anew a little before the next whole zoom level, where they have enough room. */
  const ZOOM_LEAD = 0.3;
  /** Part of the visible size that is loaded beyond each edge, so that small moves show no gaps. */
  const OVERSCAN = 0.4;

  let container: HTMLDivElement;
  let overlay: HTMLDivElement;
  let map: MapView | null = null;
  let ready = $state(false);
  const positions = new Map<HTMLElement, PhotoMapPlace>();

  onMount(() => {
    const start = camera;
    setWorkerUrl(workerUrl);
    try {
      map = new MapView({
        container,
        style: mapStyle(window.location.origin),
        center: start ? [start.longitude, start.latitude] : [0, 20],
        zoom: start?.zoom ?? 1,
        minZoom: MIN_ZOOM,
        maxZoom: MAX_ZOOM,
        attributionControl: false,
        dragRotate: false,
        pitchWithRotate: false,
        touchPitch: false,
      });
    } catch {
      // The browser has no WebGL, or it is switched off.
      onFailed();
      return;
    }
    const view = map;
    view.touchZoomRotate.disableRotation();
    view.keyboard.disableRotation();
    // Inside the map's own layer, markers can be dragged and zoomed like the map around them.
    view.getCanvasContainer().append(overlay);
    view.on("move", placeMarkers);
    view.on("moveend", settle);
    view.on("load", () => {
      ready = true;
      settle();
    });
    return () => {
      view.remove();
      map = null;
    };
  });

  function placeMarkers() {
    if (!map) return;
    const center = map.getCenter().lng;
    for (const [element, place] of positions) {
      const { x, y } = map.project([nearestLongitude(place.longitude, center), place.latitude]);
      element.style.transform = `translate(${x}px, ${y}px)`;
    }
  }

  function follow(element: HTMLElement, place: PhotoMapPlace) {
    positions.set(element, place);
    placeMarkers();
    return {
      update(next: PhotoMapPlace) {
        positions.set(element, next);
        placeMarkers();
      },
      destroy: () => positions.delete(element),
    };
  }

  function settle() {
    if (!map) return;
    const center = map.getCenter().wrap();
    camera = { latitude: center.lat, longitude: center.lng, zoom: map.getZoom() };
    const bounds = map.getBounds();
    const [width, height] = [bounds.getEast() - bounds.getWest(), bounds.getNorth() - bounds.getSouth()];
    const wrap = (longitude: number) => ((longitude + 180) % 360 + 360) % 360 - 180;
    const everywhere = width * (1 + 2 * OVERSCAN) >= 360;
    onSettle(Math.max(0, Math.floor(map.getZoom() + ZOOM_LEAD)), {
      west: everywhere ? -180 : wrap(bounds.getWest() - width * OVERSCAN),
      east: everywhere ? 180 : wrap(bounds.getEast() + width * OVERSCAN),
      south: Math.max(-90, bounds.getSouth() - height * OVERSCAN),
      north: Math.min(90, bounds.getNorth() + height * OVERSCAN),
    });
  }

  /** Space to keep free at each side, so that places are beside the controls and not against the edge. */
  function padding(): Required<PaddingOptions> {
    const around = (start: number, end: number, space: number): [number, number] => {
      const free = space - start - end;
      // With hardly any room left, the map is better used as a whole.
      if (free < MARGIN) return [space / 4, space / 4];
      const margin = Math.min(MARGIN, free / 4);
      return [start + margin, end + margin];
    };
    const [top, bottom] = around(covered.top, covered.bottom, container.clientHeight);
    const [left, right] = around(covered.left, covered.right, container.clientWidth);
    return { top, bottom, left, right };
  }

  /** Returns to a part of the world that was on screen before. */
  export function show({ latitude, longitude, zoom }: MapCamera) {
    map?.jumpTo({ center: [longitude, latitude], zoom });
  }

  /** Brings a whole area into view. */
  export function fit({ west, south, east, north }: MapArea, animate = true) {
    if (!map) return;
    map.fitBounds([[west, south], [west > east ? east + 360 : east, north]], {
      padding: padding(),
      maxZoom: FIT_ZOOM,
      animate,
    });
  }

  /** Moves the map just far enough that a place is not behind other controls. */
  export function reveal(place: PhotoMapPlace) {
    if (!map) return;
    const { x, y } = map.project([nearestLongitude(place.longitude, map.getCenter().lng), place.latitude]);
    const shift = (at: number, from: number, to: number) => (at < from ? at - from : at > to ? at - to : 0);
    const { top, bottom, left, right } = padding();
    const offset: [number, number] = [
      shift(x, left, container.clientWidth - right),
      shift(y, top, container.clientHeight - bottom),
    ];
    if (offset[0] !== 0 || offset[1] !== 0) map.panBy(offset);
  }

  export function zoomBy(levels: number) {
    map?.easeTo({ zoom: Math.round(map.getZoom()) + levels });
  }

  $effect(() => {
    const features = trips.flatMap(({ stops }) => {
      const line = routeLine(stops);
      return [
        ...(line.length > 1 ? [{ type: "Feature" as const, properties: {}, geometry: { type: "LineString" as const, coordinates: line } }] : []),
        ...line.map((coordinates) => ({ type: "Feature" as const, properties: {}, geometry: { type: "Point" as const, coordinates } })),
      ];
    });
    if (!ready) return;
    untrack(() => map?.getSource<GeoJSONSource>(TRIP_SOURCE)?.setData({ type: "FeatureCollection", features }));
  });

  /** Whether a marker shows photos of the chosen place, which can be split up or merged at other zooms. */
  function isSelected(place: PhotoMapPlace): boolean {
    return selected !== null && (contains(selected.area, place.latitude, place.longitude) ||
      contains(place.area, selected.latitude, selected.longitude));
  }
</script>

<div class="map" role="region" aria-label="Map" bind:this={container}>
  <div class="markers" bind:this={overlay}>
    {#each places as place (`${place.cover.id} ${place.latitude} ${place.longitude}`)}
      <div class="position" class:is-raised={isSelected(place)} use:follow={place}>
        <PhotoMapMarker {compact} onSelect={() => onSelect(place)} {place} selected={isSelected(place)} />
      </div>
    {/each}
  </div>
</div>

<style>
  /* Clipped rather than hidden, so that focusing a marker beyond the edge cannot scroll the map away. */
  .map {
    position: absolute;
    inset: 0;
    overflow: clip;
    background: var(--color-bg);
  }

  .markers {
    position: absolute;
    inset: 0;
    z-index: 1;
    pointer-events: none;
  }

  .position {
    position: absolute;
    top: 0;
    left: 0;
    will-change: transform;
  }

  .position > :global(*) {
    pointer-events: auto;
  }

  .position:hover,
  .position:focus-within {
    z-index: 2;
  }

  .position.is-raised {
    z-index: 1;
  }
</style>
