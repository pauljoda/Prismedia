import { describe, expect, it } from "vitest";
import { PRISM_HEAT_STOPS, prismHeatColor } from "./prism-scale";

describe("prismHeatColor", () => {
  it("anchors the ends of the scale on the quietest and busiest paper", () => {
    expect(prismHeatColor(0)).toBe("rgb(49 49 55)");
    expect(prismHeatColor(1)).toBe("rgb(247 242 231)");
  });

  it("interpolates between neighbouring stops", () => {
    // Halfway along the first of two segments: (56,56,62) and (139,136,128) meet at (98,96,95).
    expect(prismHeatColor(1 / 4)).toBe("rgb(94 93 92)");
  });

  it("clamps out-of-range and non-finite positions", () => {
    expect(prismHeatColor(-3)).toBe(prismHeatColor(0));
    expect(prismHeatColor(9)).toBe(prismHeatColor(1));
    expect(prismHeatColor(Number.NaN)).toBe(prismHeatColor(0));
  });

  it("emits an alpha channel only when the colour is translucent", () => {
    expect(prismHeatColor(1, 1)).toBe("rgb(247 242 231)");
    expect(prismHeatColor(1, 0.5)).toBe("rgb(247 242 231 / 0.500)");
    expect(prismHeatColor(1, 2)).toBe("rgb(247 242 231)");
  });
});

describe("PRISM_HEAT_STOPS", () => {
  it("spans the full gradient range in quiet-to-busy order", () => {
    expect(PRISM_HEAT_STOPS[0]).toMatchObject({ offset: 0, color: "#313137" });
    expect(PRISM_HEAT_STOPS.at(-1)).toMatchObject({ offset: 1, color: "#f7f2e7" });
    expect(PRISM_HEAT_STOPS.map((stop) => stop.offset)).toEqual(
      [...PRISM_HEAT_STOPS.map((stop) => stop.offset)].sort((a, b) => a - b),
    );
  });
});
