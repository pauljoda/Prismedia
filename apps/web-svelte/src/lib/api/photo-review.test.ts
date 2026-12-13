import { afterEach, describe, expect, it, vi } from "vitest";
import { PROBLEM_CODE } from "$lib/api/generated/codes";
import { shiftPhotoDates } from "./photo-review";

function answer(status: number, body: unknown) {
  vi.stubGlobal("fetch", vi.fn(async () => new Response(JSON.stringify(body), {
    status,
    headers: { "content-type": "application/json" },
  })));
}

describe("shifting photo dates", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("tells dates that changed in the meantime apart from a failure", async () => {
    const shift = () => shiftPhotoDates(["a"], "2025-12-07T07:47:30", 60);

    answer(200, { updated: 1 });
    expect(await shift()).toBe(true);

    answer(409, { code: PROBLEM_CODE.photoDatesChanged, message: "The dates changed." });
    expect(await shift()).toBe(false);

    answer(500, { code: "server_error", message: "Try again." });
    await expect(shift()).rejects.toThrow("Try again.");
  });
});
