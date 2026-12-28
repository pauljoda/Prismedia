import { REQUEST_MEDIA_KIND, type RequestMediaKindCode } from "$lib/api/generated/codes";
import type { ExternalIdentity, ManagedDiscoverySearchResult, RequestSearchResult } from "$lib/api/generated/model";
import type { EntityMetadataProposal } from "$lib/api/identify-types";
import { numericValue, requestKindInfo } from "./request-helpers";

/**
 * What a search result already knows about a title. It travels in history state, so the request page can
 * draw the title on its first frame while the provider is still looking up the rest.
 */
export interface RequestPreview {
  kind: RequestMediaKindCode;
  externalIdentity: ExternalIdentity;
  title: string;
  year: number | null;
  overview: string | null;
  posterUrl: string | null;
  tags: string[];
  /** True when the search left restricted titles out, so the preview is safe to show in every mode. */
  hideNsfw: boolean;
}

/** Keeps the details a metadata plugin's search returned for one result. */
export function previewFromSearchResult(
  kind: RequestMediaKindCode,
  result: RequestSearchResult & { externalIdentity: ExternalIdentity },
  hideNsfw: boolean,
): RequestPreview {
  return {
    kind,
    externalIdentity: identityOf(result.externalIdentity),
    title: result.title,
    year: numericValue(result.year),
    overview: result.overview,
    posterUrl: result.posterUrl,
    tags: [...(result.tags ?? [])],
    hideNsfw,
  };
}

/** Keeps the details a connected manager's search returned for one result. */
export function previewFromManagerResult(
  kind: RequestMediaKindCode,
  result: ManagedDiscoverySearchResult,
  hideNsfw: boolean,
): RequestPreview {
  return {
    kind,
    externalIdentity: identityOf(result.externalIdentity),
    title: result.title,
    year: numericValue(result.year),
    overview: result.metadata?.overview ?? null,
    posterUrl: result.metadata?.posterUrl ?? null,
    tags: [...(result.metadata?.tags ?? [])],
    hideNsfw,
  };
}

/**
 * Returns the preview only when it describes the title this route opens and may be shown in the current mode.
 * A stale or foreign history entry must never name a different title.
 */
export function matchingRequestPreview(
  preview: RequestPreview | undefined,
  route: { kind: RequestMediaKindCode; namespace: string | null; value: string; hideNsfw: boolean },
): RequestPreview | null {
  if (!preview || preview.kind !== route.kind || (route.hideNsfw && !preview.hideNsfw)) return null;
  return preview.externalIdentity.namespace === route.namespace && preview.externalIdentity.value === route.value
    ? preview
    : null;
}

/** Shapes the known details, or none at all, as the proposal the review layout draws before the real one lands. */
export function pendingRequestProposal(
  kind: RequestMediaKindCode,
  provider: string,
  preview: RequestPreview | null,
): EntityMetadataProposal {
  const info = requestKindInfo(kind) ?? requestKindInfo(REQUEST_MEDIA_KIND.book)!;
  return {
    proposalId: "pending",
    provider,
    targetKind: info.entityKind,
    patch: {
      title: preview?.title ?? null,
      description: preview?.overview ?? null,
      externalIds: {},
      urls: [],
      tags: preview?.tags ?? [],
      credits: [],
      dates: {},
      stats: {},
      positions: {},
    },
    images: [],
    children: [],
    relationships: [],
    candidates: [],
  };
}

function identityOf(identity: ExternalIdentity): ExternalIdentity {
  return { namespace: identity.namespace, value: identity.value };
}
