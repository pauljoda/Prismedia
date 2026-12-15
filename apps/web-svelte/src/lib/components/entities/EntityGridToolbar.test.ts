import { fireEvent, render, screen, within } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import EntityGridToolbar from "./EntityGridToolbar.test-harness.svelte";

describe("EntityGridToolbar", () => {
  it("keeps selection available alongside search and display controls", async () => {
    render(EntityGridToolbar, { props: { canClearFilters: false } });
    const viewRow = screen.getByRole("radio", { name: "Grid view" }).closest(".controls-row");
    expect(viewRow).toContainElement(screen.getByRole("button", { name: "Filters" }));
    expect(viewRow).not.toContainElement(screen.getByRole("searchbox"));
    const selectionRow = screen.getByRole("status");
    const select = within(selectionRow).getByRole("button", { name: "Select" });
    expect(viewRow).not.toContainElement(select);
    await fireEvent.click(select);
    expect(within(selectionRow).getByText("0 selected")).toBeInTheDocument();
    await fireEvent.click(within(selectionRow).getByRole("button", { name: "Done" }));
    expect(within(selectionRow).queryByText("0 selected")).not.toBeInTheDocument();
  });

  it("keeps manual secondary-row collapse as the public persisted callback", async () => {
    const onBarsCollapsedChange = vi.fn();
    render(EntityGridToolbar, { props: { onBarsCollapsedChange } });

    await fireEvent.click(screen.getByRole("button", { name: "Hide active filters" }));
    expect(onBarsCollapsedChange).toHaveBeenCalledWith(true);
    expect(screen.getByRole("button", { name: "Show active filters" })).toBeInTheDocument();
    expect(screen.getByRole("radio", { name: "Grid view" })).toBeInTheDocument();

    await fireEvent.click(screen.getByRole("button", { name: "Show active filters" }));
    expect(onBarsCollapsedChange).toHaveBeenLastCalledWith(false);
  });

  it("keeps selection available when active filters are collapsed", async () => {
    render(EntityGridToolbar);

    await fireEvent.click(screen.getByRole("button", { name: "Select" }));
    await fireEvent.click(screen.getByRole("button", { name: "Hide active filters" }));
    const selectionRow = screen.getByRole("status");
    expect(within(selectionRow).getByText("0 selected")).toBeInTheDocument();

    await fireEvent.click(within(selectionRow).getByRole("button", { name: "Done" }));
    expect(screen.getByRole("button", { name: "Select" })).toBeVisible();
  });
});
