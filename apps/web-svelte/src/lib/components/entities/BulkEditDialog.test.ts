import { fireEvent, render, screen, waitFor, within } from "@testing-library/svelte";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { BulkEditor } from "$lib/entities/bulk-edit.svelte";
import { ENTITY_KIND } from "$lib/entities/entity-codes";
import BulkEditDialog from "./BulkEditDialog.svelte";

const search = vi.hoisted(() => vi.fn());
vi.mock("$lib/entities/entity-picker-search", () => ({ searchEntityPickerItems: search }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/entities/bulk-edit.svelte", () => ({ MAX_BULK_TAGS: 2 }));

const spring = { id: "a", title: "Spring", thumbnailUrl: null };
const winter = { id: "b", title: "Winter", thumbnailUrl: null };
const previewItems = ["First", "Second", null, "Fourth", "Last"].map((title, index) => ({
  title, entityId: String(index), willChange: index === 4, skipped: !title, revision: index === 4 ? "sample" : null,
}));

function show(state: Partial<BulkEditor> = {}) {
  const editor = {
    ids: previewItems.map(item => item.entityId),
    addTags: [], removeTags: [], markOrganized: false, previewItems: [],
    changedCount: 0, unchangedCount: 0, skippedCount: 0, failedCount: 0, undoneCount: 0,
    totalCount: 5, processedCount: 0, plannedCount: 0,
    error: null, busy: false, hasHistory: false, canPreview: false, canApply: false, canUndo: false, canRetry: false,
    isDraft: true, isPreview: false, isApplying: false, isUndoing: false, isResult: false, isUndoResult: false,
    preview: vi.fn(), apply: vi.fn(), retry: vi.fn(), undo: vi.fn(), edit: vi.fn(),
    ...state,
  } satisfies Partial<BulkEditor>;
  const onClose = vi.fn();
  render(BulkEditDialog, { editor: editor as BulkEditor, onClose });
  return { editor, onClose };
}

const button = (name: string) => screen.getByRole("button", { name });

describe("Bulk edit dialog", () => {
  beforeEach(() => {
    search.mockReset().mockResolvedValue([spring, winter]);
  });

  it("prevents empty previews and only lets existing visible tags be selected in one direction", async () => {
    const { editor } = show();
    expect(screen.getByText(/everyone who uses this library/)).toBeInTheDocument();
    expect(button("Preview changes")).toBeDisabled();
    expect(screen.queryByRole("button", { name: /Apply/ })).toBeNull();
    await waitFor(() => expect(document.activeElement).toBe(screen.getByText("Edit 5 items", { selector: "p" })));
    await fireEvent.click(button("Add Tags to add"));
    await waitFor(() => expect(search).toHaveBeenCalledWith(ENTITY_KIND.tag, "", { hideNsfw: true }));
    await fireEvent.click((await screen.findByText(spring.title)).closest('[role="option"]')!);
    expect(editor.addTags).toEqual([spring]);
    await fireEvent.click(button("Add Tags to add"));
    await waitFor(() => expect(screen.queryByText(winter.title)).toBeNull());
    await fireEvent.click(button("Add Tags to remove"));
    const menu = within(await screen.findByLabelText("Tags to remove", { selector: '[role="dialog"]' }));
    const option = (await menu.findByText(winter.title)).closest('[role="option"]')!;
    expect(menu.queryByText(spring.title)).toBeNull();
    await fireEvent.click(option);
    expect(editor.removeTags).toEqual([winter]);
    search.mockResolvedValue([]);
    await fireEvent.input(menu.getByLabelText("Search Tags to remove"), { target: { value: "New name" } });
    expect(await screen.findByText("No tags found")).toBeInTheDocument();
    expect(screen.queryByText('Add "New name"')).toBeNull();
    expect(editor.apply).not.toHaveBeenCalled();
  });

  it("enforces the combined tag limit", () => {
    show({ canPreview: true, addTags: [spring, winter], removeTags: [{ id: "c", title: "Summer", thumbnailUrl: null }] });
    expect(screen.getByRole("alert")).toHaveTextContent("Choose up to 2 tags across both fields.");
    expect(button("Preview changes")).toBeDisabled();
  });

  it("previews organization edits without writing and preserves the draft on errors", async () => {
    const { editor } = show({ canPreview: true, error: "Preview unavailable" });
    expect(screen.getByRole("alert")).toHaveTextContent("Preview unavailable");
    await fireEvent.click(screen.getByRole("checkbox", { name: "Mark as organized" }));
    expect(editor.markOrganized).toBe(true);
    await fireEvent.click(button("Preview changes"));
    expect(editor.preview).toHaveBeenCalledOnce();
    expect(editor.apply).not.toHaveBeenCalled();
  });

  it("puts affected titles first and shows the requested edits, counts and exceptions before applying", async () => {
    const { editor } = show({
      isDraft: false, isPreview: true, canApply: true, hasHistory: true, previewItems,
      plannedCount: 1, unchangedCount: 3, skippedCount: 1, addTags: [spring], removeTags: [winter],
    });
    expect(screen.getByRole("dialog")).toHaveTextContent("Add tags Spring");
    expect(screen.getByRole("dialog")).toHaveTextContent("Remove tags Winter");
    expect(screen.getByText(/replaces the previous edit/)).toBeInTheDocument();
    const list = within(screen.getByRole("list", { name: "Selected items" }));
    expect(list.getAllByRole("listitem")[0]).toHaveTextContent("Last Will change");
    expect(list.getByText("Unavailable item")).toBeInTheDocument();
    expect(list.queryByText("Fourth")).toBeNull();
    await fireEvent.click(button("Show all 5 items"));
    expect(list.getByText("Fourth")).toBeInTheDocument();
    expect(screen.getAllByRole("definition").map(value => value.textContent)).toEqual(["1", "3", "1"]);
    expect(editor.apply).not.toHaveBeenCalled();
    await fireEvent.click(button("Apply to 1 item"));
    expect(editor.apply).toHaveBeenCalledOnce();
  });

  it("offers a way to revise a preview with no changes", async () => {
    const { editor } = show({ isDraft: false, isPreview: true, unchangedCount: 5 });
    expect(button("Apply changes")).toBeDisabled();
    await fireEvent.click(button("Back"));
    expect(editor.edit).toHaveBeenCalledOnce();
  });

  it.each([
    { title: "Checking selected items", isDraft: true, isApplying: false, isUndoing: false },
    { title: "Applying changes", isDraft: false, isApplying: true, isUndoing: false },
    { title: "Undoing changes", isDraft: false, isApplying: false, isUndoing: true },
  ])("announces progress and prevents dismissal during $title", async ({ title, ...phase }) => {
    const { onClose } = show({ ...phase, busy: true, processedCount: 2 });
    expect(screen.getByRole("progressbar", { name: "2 of 5 items" })).toHaveAttribute("aria-valuenow", "40");
    expect(screen.queryByRole("button")).toBeNull();
    await waitFor(() => expect(document.activeElement).toBe(screen.getByText(title, { selector: "p" })));
    await fireEvent.keyDown(document.activeElement!, { key: "Escape" });
    expect(onClose).not.toHaveBeenCalled();
  });

  it.each([false, true])("retries only the failures after a partial result (undo = %s)", async isUndoResult => {
    const { editor } = show({
      isDraft: false, isResult: true, isUndoResult, canRetry: true, failedCount: 1, changedCount: 4,
      lastChanges: { addTagIds: ["a"], removeTagIds: ["b", "c"], markOrganized: true },
    });
    expect(screen.getByText("Add 1 tag · Remove 2 tags · Mark as organized")).toBeInTheDocument();
    expect(screen.getByText("Unconfirmed")).toBeInTheDocument();
    expect(screen.getByText("Resume edit")).toBeInTheDocument();
    expect(screen.getByText(/Retry to confirm interrupted changes/)).toBeInTheDocument();
    await fireEvent.click(button("Retry unconfirmed"));
    expect(editor.retry).toHaveBeenCalledOnce();
    expect(editor.apply).not.toHaveBeenCalled();
    expect(screen.queryByRole("button", { name: "Undo" })).toBeNull();
  });

  it("offers undo for successful changes and explains how to reopen the result", async () => {
    const { editor, onClose } = show({ isDraft: false, isResult: true, canUndo: true, changedCount: 5 });
    expect(screen.getByText("Last edit")).toBeInTheDocument();
    await fireEvent.click(button("Undo"));
    expect(editor.undo).toHaveBeenCalledOnce();
    expect(onClose).not.toHaveBeenCalled();
    await fireEvent.click(button("Done"));
    expect(onClose).toHaveBeenCalledOnce();
  });

  it("reports undone items without offering a second undo", () => {
    show({ isDraft: false, isResult: true, isUndoResult: true, undoneCount: 4, skippedCount: 1 });
    expect(screen.getByText("Undone").parentElement).toHaveTextContent("Undone 4");
    expect(screen.getByText("Skipped").parentElement).toHaveTextContent("Skipped 1");
    expect(screen.getByText(/unavailable or had changed/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Undo" })).toBeNull();
  });
});
