import { beforeEach, describe, expect, it, vi } from "vitest";
import { applyItem, checkBulkEdit, undoItem } from "$lib/api/bulk-edit";
import { clearEntityIndexPageCache } from "$lib/components/entities/entity-index-page.svelte";
import { BulkEditor, MAX_BULK_TAGS } from "./bulk-edit.svelte";

vi.mock("$lib/api/bulk-edit", () => ({
  applyItem: vi.fn(), checkBulkEdit: vi.fn(), undoItem: vi.fn(),
}));
vi.mock("$lib/components/entities/entity-index-page.svelte", () => ({
  clearEntityIndexPageCache: vi.fn(),
}));
const tag = { id: "summer", title: "Private tag", thumbnailUrl: null };
const changed = { changed: true, skipped: false };
const skip = { changed: false, skipped: true };
const planned = (entityId: string) => ({
  entityId, title: "Private title", revision: "previous-" + entityId, willChange: true, skipped: false,
});
function start(hide = () => true) {
  const editor = new BulkEditor(hide);
  editor.restore("admin");
  editor.open(["a", "b", "c", "d", "a"]);
  editor.addTags = [tag];
  return editor;
}

describe("Bulk edits", () => {
  beforeEach(() => {
    sessionStorage.clear();
    vi.resetAllMocks();
    vi.mocked(checkBulkEdit).mockResolvedValue({ items: [
      planned("a"), planned("b"), { ...planned("c"), willChange: false },
      { ...planned("d"), willChange: false, skipped: true, revision: null, title: null },
    ] });
    vi.mocked(applyItem).mockResolvedValue(changed);
    vi.mocked(undoItem).mockResolvedValue(changed);
  });

  it("rejects overlapping, oversized or empty edits and invalidates preview on Back", async () => {
    const editor = start();
    editor.removeTags = [tag];
    expect(editor.canPreview).toBe(false);
    editor.addTags = Array.from({ length: MAX_BULK_TAGS }, (_, i) => ({ ...tag, id: String(i) }));
    expect(editor.canPreview).toBe(false);
    editor.addTags = editor.removeTags = [];
    expect(editor.canPreview).toBe(false);
    editor.markOrganized = true;
    await editor.preview();
    expect(editor.canApply).toBe(true);
    editor.edit();
    await editor.apply();
    expect(applyItem).not.toHaveBeenCalled();
  });

  it("fails closed on a partial second preview and never submits unreviewed items", async () => {
    const editor = start();
    editor.open(Array.from({ length: 201 }, (_, i) => String(i)));
    editor.markOrganized = true;
    vi.mocked(checkBulkEdit).mockImplementation(async ({ entityIds }) =>
      ({ items: entityIds.length === 200 ? entityIds.map(planned) : [] }));
    await editor.preview();
    expect(checkBulkEdit).toHaveBeenCalledTimes(2);
    expect(editor.error).toBeTruthy();
    expect(editor.isDraft).toBe(true);
    await editor.apply();
    expect(applyItem).not.toHaveBeenCalled();
  });

  it("deduplicates targets, captures the reviewed changes, and rechecks privacy for each write", async () => {
    let hidden = false;
    const editor = start(() => hidden);
    editor.removeTags = [{ ...tag, id: "winter" }];
    editor.markOrganized = true;
    await editor.preview();
    const changes = { addTagIds: [tag.id], removeTagIds: ["winter"], markOrganized: true };
    expect(checkBulkEdit).toHaveBeenCalledWith({ ...changes, entityIds: ["a", "b", "c", "d"] }, false);
    expect(editor).toMatchObject({ plannedCount: 2, skippedCount: 1, unchangedCount: 1 });
    expect(applyItem).not.toHaveBeenCalled();
    hidden = true;
    editor.markOrganized = false;
    vi.mocked(applyItem).mockResolvedValueOnce(skip);
    await Promise.all([editor.apply(), editor.apply()]);
    expect(applyItem).toHaveBeenCalledTimes(2);
    expect(applyItem).toHaveBeenCalledWith(expect.objectContaining({ ...changes, entityId: "b" }), true);
    expect(editor).toMatchObject({ changedCount: 1, skippedCount: 2, unchangedCount: 1, version: 1 });
    expect(clearEntityIndexPageCache).toHaveBeenCalledTimes(1);
    expect(JSON.stringify(sessionStorage)).not.toContain("Private");
    editor.close();
    editor.open(["another"]);
    editor.close();
    editor.reopen();
    await editor.undo();
    expect(undoItem).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({ entityId: "b" }), true);
    expect(editor.hasHistory).toBe(false);
  });

  it("resumes only unacknowledged edits after reload, scoped to the same admin and operation", async () => {
    const editor = start();
    await editor.preview();
    vi.mocked(applyItem).mockRejectedValueOnce(new Error("response lost"));
    await editor.apply();
    expect(editor).toMatchObject({ failedCount: 1, changedCount: 1, canRetry: true, canUndo: false });
    const other = new BulkEditor();
    other.restore("other");
    expect(other.hasHistory).toBe(false);
    const reload = new BulkEditor();
    reload.restore("admin");
    expect(reload.visible).toBe(false);
    reload.reopen();
    expect(applyItem).toHaveBeenCalledTimes(2);
    await reload.retry();
    expect(applyItem).toHaveBeenCalledTimes(3);
    expect(vi.mocked(applyItem).mock.calls[2]).toEqual(vi.mocked(applyItem).mock.calls[0]);
    expect(reload).toMatchObject({ changedCount: 2, failedCount: 0, canUndo: true });
    vi.mocked(undoItem).mockResolvedValueOnce(skip).mockRejectedValueOnce(new Error("offline"));
    await reload.undo();
    expect(reload).toMatchObject({ failedCount: 1, skippedCount: 2, canRetry: true, isUndoResult: true });
    const retry = new BulkEditor();
    retry.restore("admin");
    retry.reopen();
    await retry.retry();
    expect(vi.mocked(undoItem).mock.calls[2]).toEqual(vi.mocked(undoItem).mock.calls[1]);
    expect(retry).toMatchObject({ undoneCount: 1, skippedCount: 2, canUndo: false, hasHistory: false });
    expect(applyItem).toHaveBeenCalledTimes(3);
  });

  it("checkpoints before the first response and never writes automatically on reload", async () => {
    const editor = start();
    await editor.preview();
    let complete!: () => void;
    vi.mocked(applyItem).mockImplementationOnce(() => new Promise(resolve => {
      complete = () => resolve(changed);
    }));
    const applying = editor.apply();
    editor.close();
    expect(editor).toMatchObject({ visible: true, busy: true, isApplying: true });
    const reload = new BulkEditor();
    reload.restore("admin");
    expect(reload.interrupted).toBe(true);
    expect(applyItem).toHaveBeenCalledTimes(2);
    complete();
    await applying;
    expect(editor).toMatchObject({ processedCount: 2, canUndo: true });
  });
});
