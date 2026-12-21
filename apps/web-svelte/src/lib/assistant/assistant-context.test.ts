import { describe, expect, it } from "vitest";
import { AssistantContextStore } from "./assistant-context.svelte";
import { ENTITY_KIND } from "$lib/api/generated/codes";

describe("assistant navigation context", () => {
  it("freezes a playhead only for an explicitly carried title and clears it on reset", () => {
    const context = new AssistantContextStore();
    const video = { id: "episode", kind: ENTITY_KIND.videoEpisode, title: "First light" };
    const remove = context.publish(video);
    let seconds = 125.6;
    const detach = context.trackPosition(() => seconds);
    context.carry("/videos/episode", true);
    seconds = 130;
    detach();
    remove();
    expect(context.current).toEqual(video);
    expect(context.positionSeconds()).toBe(125);
    context.clearCarried();
    expect(context.current).toBeNull();
    expect(context.positionSeconds()).toBeNull();
    const clear = context.publish(video);
    context.carry("/videos/episode", false);
    clear();
    expect(context.current).toBeNull();
  });
});

it("sends only ordered, distinct IDs and keeps a removed video's timestamp off manual context", () => {
  const context = new AssistantContextStore();
  const video = { id: "episode", kind: ENTITY_KIND.videoEpisode, title: "First light" };
  const film = { id: "film", kind: ENTITY_KIND.movie, title: "Dawn" };
  context.publish(video);
  context.trackPosition(() => 213.4);
  context.add(film);
  context.add(video);
  context.add(film);
  expect(context.take()).toEqual({ entityId: video.id, route: null, positionSeconds: 213, additionalEntityIds: [film.id] });
  expect(context.pending).toEqual([video]);
  context.remove(video.id);
  context.add(film);
  expect(context.take()).toEqual({ entityId: film.id, route: null, positionSeconds: null, additionalEntityIds: [] });
  expect(context.take()).toBeNull();
});

it("keeps manual choices when navigating, including a full set, until the conversation resets", () => {
  const context = new AssistantContextStore();
  const movie = { id: "movie", title: "Dawn", kind: ENTITY_KIND.movie };
  for (let index = 0; index < 9; index++) context.add({ ...movie, id: String(index) });
  const leave = context.publish(movie);
  expect(context.pending.map(item => item.id)).toEqual(["0", "1", "2", "3", "4", "5", "6", "7"]);
  leave();
  expect(context.pending.length).toBe(8);
  context.clearSelection();
  expect(context.pending).toEqual([]);
});
