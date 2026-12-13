import type { StyleSpecification } from "maplibre-gl";
import { MAP_LAYER } from "$lib/api/generated/codes";

/** Deepest tiles the server has. The map enlarges them when it goes closer. */
const MAX_ZOOM = { outlines: 6, labels: 7 } as const;

/** The neutral surfaces of the app, as plain colors, because the map is not drawn with CSS. */
const COLOR = {
  sea: "#07090d",
  land: "#17191d",
  river: "#0c0f15",
  region: "#24262b",
  border: "#4a4d55",
  town: "#92959d",
} as const;

/** Line that joins the stops of a trip, and the dark edge that keeps it readable over borders. */
const ROUTE = { line: "#8ea3d6", edge: "#05070b", stop: "#f5f5f6" } as const;

/** Source and layers of the trips, which the page fills. */
export const TRIP_SOURCE = "trips";
export const TRIP_LAYERS = { edge: "trip-edges", line: "trip-lines", stop: "trip-stops" } as const;

/**
 * A quiet dark map of land, water, borders, and towns. Every part of it comes from this server, so nobody
 * else learns which places are looked at.
 */
export function mapStyle(origin: string): StyleSpecification {
  const tiles = (layer: keyof typeof MAX_ZOOM) => ({
    type: "vector" as const,
    tiles: [`${origin}/api/map/${MAP_LAYER[layer]}/{z}/{x}/{y}`],
    maxzoom: MAX_ZOOM[layer],
  });
  const outlines = MAP_LAYER.outlines;
  return {
    version: 8,
    sources: {
      [outlines]: tiles("outlines"),
      [MAP_LAYER.labels]: tiles("labels"),
      [TRIP_SOURCE]: { type: "geojson", data: { type: "FeatureCollection", features: [] } },
    },
    layers: [
      { id: "sea", type: "background", paint: { "background-color": COLOR.sea } },
      { id: "land", type: "fill", source: outlines, "source-layer": "land", paint: { "fill-color": COLOR.land } },
      {
        id: "rivers",
        type: "line",
        source: outlines,
        "source-layer": "rivers",
        paint: { "line-color": COLOR.river, "line-width": ["interpolate", ["linear"], ["zoom"], 3, 0.6, 8, 2] },
      },
      { id: "water", type: "fill", source: outlines, "source-layer": "water", paint: { "fill-color": COLOR.sea } },
      {
        id: "regions",
        type: "line",
        source: outlines,
        "source-layer": "regions",
        minzoom: 3,
        paint: { "line-color": COLOR.region, "line-width": 1 },
      },
      {
        id: "borders",
        type: "line",
        source: outlines,
        "source-layer": "borders",
        filter: ["==", ["get", "settled"], true],
        paint: { "line-color": COLOR.border, "line-width": ["interpolate", ["linear"], ["zoom"], 1, 0.5, 6, 1.2] },
      },
      {
        id: "disputed-borders",
        type: "line",
        source: outlines,
        "source-layer": "borders",
        filter: ["!=", ["get", "settled"], true],
        paint: { "line-color": COLOR.border, "line-width": 1, "line-dasharray": [2, 2] },
      },
      {
        id: "towns",
        type: "symbol",
        source: MAP_LAYER.labels,
        "source-layer": "places",
        minzoom: 3,
        filter: ["<=", ["get", "from"], ["zoom"]],
        layout: {
          "text-field": ["get", "name"],
          "text-font": ["Inter Variable"],
          "text-size": 11.5,
          "text-padding": 6,
          "symbol-sort-key": ["get", "from"],
        },
        paint: { "text-color": COLOR.town, "text-halo-color": COLOR.sea, "text-halo-width": 1.2 },
      },
      {
        id: TRIP_LAYERS.edge,
        type: "line",
        source: TRIP_SOURCE,
        layout: { "line-cap": "round", "line-join": "round" },
        paint: { "line-color": ROUTE.edge, "line-width": 6, "line-opacity": 0.6 },
      },
      {
        id: TRIP_LAYERS.line,
        type: "line",
        source: TRIP_SOURCE,
        layout: { "line-cap": "round", "line-join": "round" },
        paint: { "line-color": ROUTE.line, "line-width": 2.5 },
      },
      {
        id: TRIP_LAYERS.stop,
        type: "circle",
        source: TRIP_SOURCE,
        paint: {
          "circle-radius": 3.5,
          "circle-color": ROUTE.stop,
          "circle-stroke-color": ROUTE.edge,
          "circle-stroke-width": 2,
        },
      },
    ],
  };
}
