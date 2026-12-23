import { render, screen } from "@testing-library/svelte";
import { describe, expect, it } from "vitest";
import PrismediaLoadingMark from "./PrismediaLoadingMark.svelte";

describe("PrismediaLoadingMark", () => {
  it("announces the work while keeping the drawing decorative", () => {
    const { container } = render(PrismediaLoadingMark, { props: { label: "Loading library", showLabel: true } });

    expect(screen.getByRole("status", { name: "Loading library" })).toHaveAttribute("aria-busy", "true");
    expect(screen.getByText("Loading library")).toBeVisible();
    expect(container.querySelector("svg")).toHaveAttribute("aria-hidden", "true");
  });
});
