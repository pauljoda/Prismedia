import { ENTITY_KIND, resolveEntityBrowsePath } from "$lib/entities/entity-codes";
import type { AppTypes } from "$app/types";

export type AppRouteId = ReturnType<AppTypes["RouteId"]>;

/** Detail links for songs live under /audio, but Tracks owns the route in navigation. */
export function activeNavigationPath(pathname: string): string {
  return pathname.startsWith("/audio/tracks/")
    ? resolveEntityBrowsePath(ENTITY_KIND.audioTrack) ?? pathname
    : pathname;
}
