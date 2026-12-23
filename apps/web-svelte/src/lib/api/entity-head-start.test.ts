import { afterEach, describe, expect, it, vi } from "vitest";
import { EntityHeadStart } from "./entity-head-start";

afterEach(() => vi.useRealTimers());

describe("EntityHeadStart", () => {
  it("hands a pressed Entity over once and never another Entity's answer", async () => {
    const start = new EntityHeadStart<string>();
    const fetch = vi.fn().mockResolvedValue("film");
    start.begin("a", fetch);
    start.begin("a", fetch);

    expect(fetch).toHaveBeenCalledTimes(1);
    expect(start.claim("b")).toBeNull();
    await expect(start.claim("a")).resolves.toBe("film");
    expect(start.claim("a")).toBeNull();
  });

  it("does not show an answer that waited too long", () => {
    vi.useFakeTimers();
    const start = new EntityHeadStart<string>();
    start.begin("a", () => Promise.resolve("film"));
    vi.advanceTimersByTime(2_500);
    expect(start.claim("a")).toBeNull();
  });
});
