import { render } from "@testing-library/svelte";
import { PaperCut, PaperFan } from "@prismedia/ui-svelte";
import { describe, expect, it } from "vitest";

// A rounded corner softens each layer separately, so a bright sheet lying under the title sheet's
// corner shows as a light rim. Only the title sheet may reach the left edge.
describe("paper corners", () => {
  it.each([false, true])("starts every sheet of a cut under the edge before it (spectrum: %s)", (spectrum) => {
    const { container } = render(PaperCut, { spectrum });
    const faces = [...container.querySelectorAll<HTMLElement>(".face")].reverse();

    expect(faces.length).toBeGreaterThan(2);
    expect(faces.map((face) => face.classList.contains("tucked"))).toEqual(faces.map((_, index) => index > 0));
    faces.slice(1).forEach((face, index) => {
      expect(face.style.getPropertyValue("--from-at")).toBe(faces[index].style.getPropertyValue("--to-at"));
    });
    expect(faces.at(-1)).toHaveClass("last");
  });

  it("starts every sheet of a fan under the edge before it", () => {
    const { container } = render(PaperFan, { title: "Quiet Orbit" });
    const edges = [...container.querySelectorAll("path")].reverse().map((path) => {
      const [, from, to] = path.getAttribute("d")!.match(/^M(\S+) -60H([^L]+)L/)!;
      return { from: Number(from), to: Number(to) };
    });

    expect(edges.length).toBeGreaterThan(2);
    edges.slice(1).forEach(({ from }, index) => {
      expect(from).toBeLessThan(edges[index].to);
      expect(from).toBeGreaterThan(edges[index].to - 5);
    });
  });
});
