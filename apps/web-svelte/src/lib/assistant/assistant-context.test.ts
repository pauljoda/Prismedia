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
