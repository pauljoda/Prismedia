import {
  createPhotoTripAlbum,
  getPhotoMap,
  listPhotoMapPlaces,
  listPhotoTrips,
  renamePhotoTrip,
  renameTown as renameTownRequest,
  searchPlaces as searchPlacesRequest,
  setPhotoTripDismissed,
} from "$lib/api/generated/prismedia";
import type {
  PhotoMapArea as PhotoMapAreaResponse,
  PhotoMapOverview as PhotoMapOverviewResponse,
  PhotoMapPlacesResponse,
  PhotoTripAlbumResponse,
  PhotoTripsResponse,
  Place as PlaceResponse,
  PlaceSearchResponse,
  Town,
} from "$lib/api/generated/model";
import type { EntityCard } from "$lib/api/entities";
import { requestInit, unwrapGenerated, type RequestOptions } from "$lib/api/generated-response";
import type { PhotoFilters } from "$lib/api/photos";

/** A rectangle on the map in degrees. West is greater than east where it crosses the 180th meridian. */
export interface MapArea {
  west: number;
  south: number;
  east: number;
  north: number;
}

/** What the map holds before any of it is drawn. */
export interface PhotoMapOverview {
  /** Area around the matching photos, or null when none has a place. */
  area: MapArea | null;
  placed: number;
  unplaced: number;
  /** Days that have photos with a place, oldest first, whichever dates were asked for. */
  days: PhotoMapDay[];
}

export interface PhotoMapDay {
  date: string;
  count: number;
}

/** Days from the first through the last. */
export interface DayRange {
  from: string;
  to: string;
}

/** Photos that share one marker. */
export interface PhotoMapPlace {
  name: string | null;
  latitude: number;
  longitude: number;
  area: MapArea;
  count: number;
  days: DayRange | null;
  cover: EntityCard;
  /** The town behind the name, which can be renamed; null when the name is that of a wider area. */
  town: Town | null;
}

/** Several days of photos far from home. */
export interface PhotoTrip {
  days: DayRange;
  name: string;
  count: number;
  area: MapArea;
  stops: { name: string | null; latitude: number; longitude: number; count: number }[];
  covers: EntityCard[];
  albumId: string | null;
  isDismissed: boolean;
  /** Whether the viewer chose the name. */
  isRenamed: boolean;
}

/** A location with its name. */
export interface Place {
  name: string | null;
  /** Region and country. */
  area: string;
  latitude: number;
  longitude: number;
}

/** Counts the photos that have a place and finds the area around them. */
export async function fetchPhotoMap(filters: PhotoFilters, options?: RequestOptions): Promise<PhotoMapOverview> {
  const overview = unwrapGenerated<PhotoMapOverviewResponse>(
    await getPhotoMap(filters, requestInit(options)),
    "Failed to load the map",
  );
  return {
    area: overview.area && toArea(overview.area),
    placed: Number(overview.placedCount),
    unplaced: Number(overview.unplacedCount),
    days: overview.days.map(({ date, count }) => ({ date, count: Number(count) })),
  };
}

/** Loads the markers of one part of the map. */
export async function fetchPhotoMapPlaces(
  filters: PhotoFilters,
  zoom: number,
  view: MapArea,
  options?: RequestOptions,
): Promise<PhotoMapPlace[]> {
  const { places } = unwrapGenerated<PhotoMapPlacesResponse>(
    await listPhotoMapPlaces({ ...filters, zoom, view: areaParam(view) }, requestInit(options)),
    "Failed to load the places",
  );
  return places.map(({ firstDay, lastDay, ...place }) => ({
    ...place,
    latitude: Number(place.latitude),
    longitude: Number(place.longitude),
    area: toArea(place.area),
    count: Number(place.count),
    days: firstDay && lastDay ? { from: firstDay, to: lastDay } : null,
  }));
}

/** Loads every trip found in the photos, newest first. */
export async function fetchPhotoTrips(hideNsfw: boolean, options?: RequestOptions): Promise<PhotoTrip[]> {
  const { trips } = unwrapGenerated<PhotoTripsResponse>(
    await listPhotoTrips({ hideNsfw }, requestInit(options)),
    "Failed to load the trips",
  );
  return trips.map(({ firstDay, lastDay, ...trip }) => ({
    ...trip,
    days: { from: firstDay, to: lastDay },
    count: Number(trip.count),
    area: toArea(trip.area),
    stops: trip.stops.map(({ name, latitude, longitude, count }) => ({
      name,
      latitude: Number(latitude),
      longitude: Number(longitude),
      count: Number(count),
    })),
  }));
}

/** Makes an album from the photos of a trip and returns its id. */
export async function makeTripAlbum(days: DayRange, title: string, hideNsfw: boolean): Promise<string> {
  return unwrapGenerated<PhotoTripAlbumResponse>(
    await createPhotoTripAlbum({ firstDay: days.from, lastDay: days.to, title }, { hideNsfw }),
    "Failed to make the album",
  ).albumId;
}

/** Stops suggesting a trip as an album, or suggests it again. */
export async function setTripDismissed(days: DayRange, dismissed: boolean): Promise<void> {
  unwrapGenerated<unknown>(
    await setPhotoTripDismissed({ firstDay: days.from, lastDay: days.to, dismissed }),
    "Failed to save the choice",
    [204],
  );
}

/** Names a trip, or goes back to the name made from its places. */
export async function renameTrip(days: DayRange, name: string | null): Promise<void> {
  unwrapGenerated<unknown>(
    await renamePhotoTrip({ firstDay: days.from, lastDay: days.to, name }),
    "Failed to rename the trip",
    [204],
  );
}

/** Calls a town something else for everyone, or goes back to its original name. */
export async function renameTown({ name: town, region, country }: Town, name: string | null): Promise<void> {
  unwrapGenerated<unknown>(await renameTownRequest({ town, region, country, name }), "Failed to rename the place", [204]);
}

/** Finds towns by name, the best match first. */
export async function searchPlaces(query: string, options?: RequestOptions): Promise<Place[]> {
  const { places } = unwrapGenerated<PlaceSearchResponse>(
    await searchPlacesRequest({ query }, requestInit(options)),
    "Failed to search places",
  );
  return places.map(toPlace);
}

export function toPlace({ latitude, longitude, ...place }: PlaceResponse): Place {
  return { ...place, latitude: Number(latitude), longitude: Number(longitude) };
}

/** An area the way photo filters and addresses write it. */
export function areaParam({ west, south, east, north }: MapArea): string {
  return [west, south, east, north].join(",");
}

function toArea({ west, south, east, north }: PhotoMapAreaResponse): MapArea {
  return { west: Number(west), south: Number(south), east: Number(east), north: Number(north) };
}
