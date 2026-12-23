import { describe, expect, it } from "vitest";
import { ENTITY_KIND, REQUEST_MEDIA_KIND } from "$lib/api/generated/codes";
import { entityPaper } from "$lib/entities/entity-paper";
import { requestKindAccent } from "./request-kind-presentation";

describe("requestKindAccent", () => {
  it.each([
    [REQUEST_MEDIA_KIND.book, ENTITY_KIND.book],
    [REQUEST_MEDIA_KIND.author, ENTITY_KIND.bookAuthor],
    [REQUEST_MEDIA_KIND.audiobook, ENTITY_KIND.audio],
    [REQUEST_MEDIA_KIND.movie, ENTITY_KIND.movie],
    [REQUEST_MEDIA_KIND.series, ENTITY_KIND.videoSeries],
    [REQUEST_MEDIA_KIND.artist, ENTITY_KIND.musicArtist],
    [REQUEST_MEDIA_KIND.album, ENTITY_KIND.audioLibrary],
  ])("gives a %s request the paper of the item it becomes", (request, entity) => {
    expect(requestKindAccent(request)).toBe(entityPaper(entity).bright);
  });
});
