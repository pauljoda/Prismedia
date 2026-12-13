// Builds the map files the server ships with from the original Natural Earth and GeoNames downloads.
//
//   node scripts/map/build-map-data.mjs <folder with the unpacked downloads>
//
// The sources and their licenses are listed in apps/backend/src/Prismedia.Infrastructure/Places/Data/README.md.
import { existsSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { gzipSync } from "node:zlib";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
const output = path.join(root, "apps/backend/src/Prismedia.Infrastructure/Places/Data");

/** Outlines are drawn at 1:10 million, so tiles beyond this zoom would not show more. */
const OUTLINE_MAX_ZOOM = 6;
/** Regions first drawn beyond this zoom are so small that their borders would clutter the map. */
const REGION_MAX_ZOOM = 8;
/** Deepest tiles with place labels. Tiles at this zoom hold every place. */
const LABEL_MAX_ZOOM = 7;
const EXTENT = 4096;
/** Space kept around a label when deciding at which zoom it first appears, in pixels. */
const LABEL_SPACING = 64;
const TILE_PIXELS = 512;
/** Parts of cities and places that no longer exist, which would be confusing names for where a photo was taken. */
const SKIPPED_PLACES = new Set(["PPLX", "PPLQ", "PPLH", "PPLW", "PPLCH"]);

// The map library brings the code that cuts and encodes tiles; nothing else in the project needs it.
const fromWeb = createRequire(path.join(root, "apps/web-svelte/package.json"));
const mapPackage = createRequire(fromWeb.resolve("maplibre-gl/package.json"));
const load = (name) => {
  const folder = mapPackage.resolve.paths(name).map((entry) => path.join(entry, name)).find(existsSync);
  const { main, exports } = JSON.parse(readFileSync(path.join(folder, "package.json"), "utf8"));
  return import(pathToFileURL(path.join(folder, exports?.["."].import ?? main)));
};
const { GeoJSONVT } = await load("@maplibre/geojson-vt");
const { fromGeojsonVt } = await load("@maplibre/vt-pbf");

const sourceFolder = process.argv[2];
if (!sourceFolder) {
  console.error("Name the folder that holds the unpacked downloads.");
  process.exit(1);
}
const sources = new Map(
  readdirSync(sourceFolder, { recursive: true, withFileTypes: true })
    .filter((entry) => entry.isFile())
    .map((entry) => [entry.name, path.join(entry.parentPath, entry.name)]),
);
const read = (name) => {
  if (!sources.has(name)) throw new Error(`${name} is missing from ${sourceFolder}`);
  return readFileSync(sources.get(name));
};

// ---- Shapefiles ----

function readAttributes(name) {
  const data = read(`${name}.dbf`);
  const headerLength = data.readUInt16LE(8);
  const recordLength = data.readUInt16LE(10);
  const fields = [];
  for (let offset = 32, start = 1; data[offset] !== 0x0d; offset += 32) {
    const label = data.toString("latin1", offset, offset + 11).split("\0")[0].toLowerCase();
    fields.push({ label, start, length: data[offset + 16] });
    start += data[offset + 16];
  }
  return Array.from({ length: data.readUInt32LE(4) }, (_, index) => {
    const record = headerLength + index * recordLength;
    return Object.fromEntries(fields.map(({ label, start, length }) =>
      [label, data.toString("utf8", record + start, record + start + length).replaceAll("\0", "").trim()]));
  });
}

/** Reads the points of every line or ring, by shape. */
function readShapes(name) {
  const data = read(`${name}.shp`);
  const shapes = [];
  for (let offset = 100; offset < data.length;) {
    const length = data.readInt32BE(offset + 4) * 2;
    const start = offset + 8;
    offset = start + length;
    if (data.readInt32LE(start) === 0) {
      shapes.push([]);
      continue;
    }
    const partCount = data.readInt32LE(start + 36);
    const pointCount = data.readInt32LE(start + 40);
    const points = start + 44 + partCount * 4;
    const starts = Array.from({ length: partCount }, (_, part) => data.readInt32LE(start + 44 + part * 4));
    shapes.push(starts.map((first, part) => Array.from(
      { length: (starts[part + 1] ?? pointCount) - first },
      (_, point) => [data.readDoubleLE(points + (first + point) * 16), data.readDoubleLE(points + (first + point) * 16 + 8)],
    )));
  }
  return shapes;
}

const signedArea = (ring) => ring.reduce((sum, [x, y], index) => {
  const [nextX, nextY] = ring[(index + 1) % ring.length];
  return sum + x * nextY - nextX * y;
}, 0);

function contains(ring, [x, y]) {
  let inside = false;
  for (let index = 0, previous = ring.length - 1; index < ring.length; previous = index++) {
    const [ax, ay] = ring[index];
    const [bx, by] = ring[previous];
    if (ay > y !== by > y && x < ((bx - ax) * (y - ay)) / (by - ay) + ax) inside = !inside;
  }
  return inside;
}

/** Shapefiles list rings without saying which hole belongs to which outline. */
function toPolygons(rings) {
  const outlines = rings.filter((ring) => signedArea(ring) <= 0).map((ring) => [ring]);
  for (const hole of rings.filter((ring) => signedArea(ring) > 0)) {
    outlines.filter(([outline]) => contains(outline, hole[0]))
      .sort(([a], [b]) => Math.abs(signedArea(a)) - Math.abs(signedArea(b)))[0]
      ?.push(hole);
  }
  return outlines;
}

function readLayer(name, { polygons = false, include = () => true, describe = () => ({}) } = {}) {
  const attributes = readAttributes(name);
  return readShapes(name).flatMap((parts, index) => {
    const record = attributes[index];
    if (parts.length === 0 || !include(record)) return [];
    const geometry = polygons
      ? { type: "MultiPolygon", coordinates: toPolygons(parts) }
      : { type: "MultiLineString", coordinates: parts };
    return [{ type: "Feature", geometry, properties: { ...describe(record), from: Number(record.min_zoom) || 0 } }];
  });
}

// ---- Tiles ----

/** Every tile id in a file counts zoom levels from the top, then rows, then columns. */
const tileId = (z, x, y) => (4 ** z - 1) / 3 + y * 2 ** z + x;

/**
 * Cuts layers into tiles and packs them in one file: the number of tiles, then the id, position, and length of
 * each in order of id, then the compressed tiles. Tiles with the same content, such as open land, share one copy.
 */
function writeTiles(name, maxZoom, layers) {
  const indexes = Object.entries(layers).map(([layer, features]) => [layer, Array.from({ length: maxZoom + 1 }, (_, z) =>
    new GeoJSONVT(
      { type: "FeatureCollection", features: features.filter(({ properties }) => z === maxZoom || properties.from <= z + 1) },
      { maxZoom: z + 1, indexMaxZoom: z, indexMaxPoints: 0, tolerance: 2, extent: EXTENT, buffer: 64 },
    ))]);
  const entries = [];
  const blobs = [];
  const known = new Map();
  let position = 0;
  for (let z = 0; z <= maxZoom; z += 1) {
    for (let y = 0; y < 2 ** z; y += 1) {
      for (let x = 0; x < 2 ** z; x += 1) {
        const tile = {};
        for (const [layer, byZoom] of indexes) {
          const cut = byZoom[z].getTile(z, x, y);
          if (!cut?.features.length) continue;
          tile[layer] = { ...cut, features: cut.features.map((feature) => ({ ...feature, tags: tagsAt(feature.tags) })) };
        }
        if (Object.keys(tile).length === 0) continue;
        const blob = gzipSync(fromGeojsonVt(tile, { version: 2, extent: EXTENT }), { level: 9 });
        const key = blob.toString("base64");
        if (!known.has(key)) {
          known.set(key, [position, blob.length]);
          blobs.push(blob);
          position += blob.length;
        }
        entries.push([tileId(z, x, y), ...known.get(key)]);
      }
    }
  }
  const header = Buffer.alloc(4 + entries.length * 12);
  header.writeUInt32LE(entries.length, 0);
  entries.forEach((entry, index) => entry.forEach((value, field) => header.writeUInt32LE(value, 4 + index * 12 + field * 4)));
  writeFileSync(path.join(output, name), Buffer.concat([header, ...blobs]));
  console.log(`${name}: ${entries.length} tiles, ${((header.length + position) / 1e6).toFixed(1)} MB`);
}

/** Leaves out the zoom of shapes, which already decided which tiles they are in; labels still need theirs. */
function tagsAt({ from, ...tags }) {
  return tags.name === undefined ? tags : { ...tags, from };
}

// ---- Places ----

const places = read("cities500.txt").toString("utf8").split("\n").filter(Boolean)
  .map((line) => line.split("\t"))
  .filter((fields) => !SKIPPED_PLACES.has(fields[7]))
  .map((fields) => ({
    name: fields[1],
    latitude: Number(fields[4]),
    longitude: Number(fields[5]),
    country: fields[8],
    region: fields[10],
    population: Number(fields[14]),
  }))
  .sort((a, b) => b.population - a.population);

const projected = ({ latitude, longitude }) => {
  const sine = Math.sin((latitude * Math.PI) / 180);
  return [longitude / 360 + 0.5, 0.5 - Math.log((1 + sine) / (1 - sine)) / (4 * Math.PI)];
};

/** Gives each place the first zoom at which no larger place is too close to it. */
function labelPlaces() {
  const open = new Set(places);
  const labels = [];
  for (let zoom = 1; zoom <= LABEL_MAX_ZOOM + 4; zoom += 1) {
    const cell = LABEL_SPACING / (TILE_PIXELS * 2 ** zoom);
    const taken = new Map();
    const keyOf = (x, y) => y * 1e7 + x;
    const take = (x, y) => {
      const key = keyOf(Math.floor(x / cell), Math.floor(y / cell));
      taken.set(key, [...(taken.get(key) ?? []), [x, y]]);
    };
    for (const { point } of labels) take(...point);
    for (const place of open) {
      const [x, y] = projected(place);
      const column = Math.floor(x / cell);
      const row = Math.floor(y / cell);
      const crowded = [-1, 0, 1].some((dx) => [-1, 0, 1].some((dy) =>
        taken.get(keyOf(column + dx, row + dy))?.some(([ax, ay]) => Math.hypot(ax - x, ay - y) < cell)));
      if (crowded) continue;
      take(x, y);
      labels.push({ place, point: [x, y], from: zoom });
      open.delete(place);
    }
  }
  for (const place of open) labels.push({ place, from: LABEL_MAX_ZOOM + 5 });
  return labels.map(({ place, from }) => ({
    type: "Feature",
    geometry: { type: "Point", coordinates: [place.longitude, place.latitude] },
    // The deepest tiles hold everything and the map decides what to show from each label's own zoom.
    properties: { name: place.name, from: Math.min(from, LABEL_MAX_ZOOM + 5) },
  }));
}

// ---- Output ----

writeTiles("outlines.tiles", OUTLINE_MAX_ZOOM, {
  land: readLayer("ne_10m_land", { polygons: true, include: ({ featurecla }) => featurecla !== "Null island" }),
  water: readLayer("ne_10m_lakes", { polygons: true }),
  rivers: readLayer("ne_10m_rivers_lake_centerlines", { include: ({ featurecla }) => featurecla !== "Lake Centerline" }),
  regions: readLayer("ne_10m_admin_1_states_provinces_lines", { include: ({ featurecla, min_zoom }) => featurecla === "Admin-1 boundary" && Number(min_zoom) <= REGION_MAX_ZOOM }),
  borders: readLayer("ne_10m_admin_0_boundary_lines_land", {
    include: ({ featurecla }) => !["Overlay limit", "Lease limit"].includes(featurecla),
    describe: ({ featurecla }) => ({ settled: featurecla.startsWith("International boundary") }),
  }),
});
const labels = labelPlaces();
writeTiles("labels.tiles", LABEL_MAX_ZOOM, { places: labels });

const write = (name, lines) => {
  const data = gzipSync(lines.join("\n"), { level: 9 });
  writeFileSync(path.join(output, name), data);
  console.log(`${name}: ${lines.length} lines, ${(data.length / 1e6).toFixed(1)} MB`);
};
write("places.tsv.gz", places.map(({ name, latitude, longitude, country, region, population }) =>
  [name, country, region, latitude, longitude, population].join("\t")));
write("regions.tsv.gz", read("admin1CodesASCII.txt").toString("utf8").split("\n").filter(Boolean)
  .map((line) => line.split("\t").slice(0, 2).join("\t")));
write("countries.tsv.gz", read("countryInfo.txt").toString("utf8").split("\n").filter((line) => line && !line.startsWith("#"))
  .map((line) => line.split("\t")).map((fields) => [fields[0], fields[4]].join("\t")));
