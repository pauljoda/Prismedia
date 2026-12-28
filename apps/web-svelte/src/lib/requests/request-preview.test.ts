import { describe, expect, it } from "vitest";
import { ENTITY_KIND, EXTERNAL_ID_PROVIDER, REQUEST_MEDIA_KIND } from "$lib/api/generated/codes";
import { matchingRequestPreview, pendingRequestProposal, previewFromManagerResult } from "./request-preview";

const preview = previewFromManagerResult(REQUEST_MEDIA_KIND.movie, {
  entityKind: ENTITY_KIND.movie,
  title: "Arrival",
  year: "2016",
  externalIdentity: { namespace: EXTERNAL_ID_PROVIDER.tmdb, value: "329865" },
  metadata: { overview: "A linguist meets visitors.", posterUrl: "https://images.test/arrival.jpg", tags: ["Drama"] },
}, true);
const route = { kind: REQUEST_MEDIA_KIND.movie, namespace: EXTERNAL_ID_PROVIDER.tmdb, value: "329865", hideNsfw: true };

describe("request preview", () => {
  it("can be stored in history", () => {
    expect(structuredClone(preview)).toEqual(preview);
    expect(preview.year).toBe(2016);
  });

  it("belongs only to the title and mode it was made for", () => {
    expect(matchingRequestPreview(preview, route)).toBe(preview);
    expect(matchingRequestPreview(undefined, route)).toBeNull();
    expect(matchingRequestPreview(preview, { ...route, value: "1" })).toBeNull();
    expect(matchingRequestPreview(preview, { ...route, kind: REQUEST_MEDIA_KIND.series })).toBeNull();
    expect(matchingRequestPreview({ ...preview, hideNsfw: false }, route)).toBeNull();
    expect(matchingRequestPreview({ ...preview, hideNsfw: false }, { ...route, hideNsfw: false })).not.toBeNull();
  });

  it("shapes only what is known", () => {
    expect(pendingRequestProposal(REQUEST_MEDIA_KIND.movie, "radarr", preview)).toMatchObject({
      targetKind: ENTITY_KIND.movie, patch: { title: "Arrival", description: "A linguist meets visitors.", tags: ["Drama"] },
    });
    expect(pendingRequestProposal(REQUEST_MEDIA_KIND.album, "music", null)).toMatchObject({
      targetKind: ENTITY_KIND.audioLibrary, patch: { title: null, tags: [] },
    });
  });
});
