import { applyItem, checkBulkEdit, undoItem } from "$lib/api/bulk-edit";
import type { BulkEditPreviewItem, PreviewBulkEditRequest } from "$lib/api/generated/model";
import { clearEntityIndexPageCache } from "$lib/components/entities/entity-index-page.svelte";
import type { EntityPickerItem } from "$lib/components/forms/EntityPicker.svelte";
import { createOptionalContext } from "$lib/utils/context";
import { createUuid } from "$lib/utils/uuid";

export const MAX_BULK_TAGS = 200;
const PREVIEW_SIZE = 200;
type Changes = Omit<PreviewBulkEditRequest, "entityIds">;
interface Target { entityId: string; revision: string }

/** Only the last applied operation survives a reload. Never persist display names or artwork. */
interface Batch {
  operationId: string;
  changes: Changes;
  pending: Target[];
  changed: Target[];
  skipped: number;
  unchanged: number;
  undo: boolean;
  undone: number;
}

function validTargets(value: unknown): value is Target[] {
  return Array.isArray(value) && value.every(item =>
    typeof item?.entityId === "string" && typeof item.revision === "string");
}

function validBatch(value: Batch): boolean {
  return typeof value?.operationId === "string" && typeof value.undo === "boolean"
    && validTargets(value.pending) && validTargets(value.changed)
    && [value.skipped, value.unchanged, value.undone].every(n => Number.isSafeInteger(n) && n >= 0)
    && typeof value.changes?.markOrganized === "boolean"
    && [value.changes.addTagIds, value.changes.removeTagIds].every(ids =>
      Array.isArray(ids) && ids.every(id => typeof id === "string"));
}

/** One editor per app shell. A draft never replaces the previous receipt until Apply. */
export class BulkEditor {
  visible = $state(false);
  version = $state(0);
  ids = $state.raw<string[]>([]);
  addTags = $state.raw<EntityPickerItem[]>([]);
  removeTags = $state.raw<EntityPickerItem[]>([]);
  markOrganized = $state(false);
  previewItems = $state.raw<BulkEditPreviewItem[]>([]);
  error = $state<string | null>(null);
  busy = $state(false);
  processedCount = $state(0);
  totalCount = $state(0);
  private last = $state.raw<Batch | null>(null);
  private reviewing = $state(false);
  private checked = $state.raw<Changes | null>(null);
  private storageKey?: string;

  constructor(private hideNsfw: () => boolean = () => true) {}

  get isDraft() { return !this.reviewing && !this.checked; }
  get isPreview() { return !!this.checked; }
  get isResult() { return this.reviewing && !this.busy; }
  get isUndoResult() { return this.isResult && !!this.last?.undo; }
  get isUndoing() { return this.busy && !!this.batch?.undo; }
  get isApplying() { return this.busy && this.reviewing && !this.isUndoing; }
  get hasHistory() { return !!this.last && (this.last.pending.length > 0 || this.last.changed.length > 0); }
  get interrupted() { return !!this.last?.pending.length; }
  private get batch() { return this.reviewing ? this.last : null; }
  get lastChanges() { return this.batch?.changes; }
  get changedCount() { return this.batch?.changed.length ?? 0; }
  get skippedCount() { return this.batch?.skipped ?? this.previewItems.filter(item => item.skipped).length; }
  get unchangedCount() {
    return this.batch?.unchanged ?? this.previewItems.filter(item => !item.skipped && !item.willChange).length;
  }
  get plannedCount() { return this.previewItems.filter(item => !item.skipped && item.willChange).length; }
  get failedCount() { return this.batch?.pending.length ?? 0; }
  get undoneCount() { return this.batch?.undone ?? 0; }
  get canPreview() {
    const tags = [...this.addTags, ...this.removeTags];
    return this.isDraft && !this.busy && this.ids.length > 0 && (tags.length > 0 || this.markOrganized)
      && tags.length <= MAX_BULK_TAGS && new Set(tags.map(tag => tag.id)).size === tags.length;
  }
  get canApply() { return !this.busy && this.isPreview && this.plannedCount > 0; }
  get canUndo() { return this.isResult && !this.isUndoResult && !this.interrupted && this.changedCount > 0; }
  get canRetry() { return this.isResult && this.interrupted; }

  /** Recovery is passive. Resuming a write always requires an explicit action. */
  restore(userId: string) {
    this.storageKey = `prismedia:bulk-edit:v1:${userId}`;
    try {
      const saved = sessionStorage.getItem(this.storageKey);
      if (saved) {
        const batch: Batch = JSON.parse(saved);
        if (validBatch(batch)) this.last = batch;
      }
    } catch { /* Storage may be unavailable. In-memory undo still works. */ }
  }

  private save(batch: Batch) {
    this.last = batch;
    if (!this.storageKey) return;
    try {
      if (this.hasHistory) sessionStorage.setItem(this.storageKey, JSON.stringify(batch));
      else sessionStorage.removeItem(this.storageKey);
    } catch {
      this.error = "This browser couldn’t save the result. Reloading may lose retry and undo.";
    }
  }

  open(ids: string[]) {
    if (this.busy || !ids.length) return;
    this.close();
    this.ids = [...new Set(ids)];
    this.visible = true;
  }

  reopen() {
    if (this.busy || !this.hasHistory) return;
    this.reviewing = true;
    this.visible = true;
  }

  close() {
    if (this.busy) return;
    this.visible = this.reviewing = this.markOrganized = false;
    this.ids = [];
    this.addTags = [];
    this.removeTags = [];
    this.edit();
  }

  edit() {
    if (this.busy) return;
    this.checked = null;
    this.previewItems = [];
    this.error = null;
  }

  /** Check each explicit selection once. An incomplete response invalidates the whole preview. */
  async preview() {
    if (!this.canPreview) return;
    this.busy = true;
    this.error = null;
    this.totalCount = this.ids.length;
    this.processedCount = 0;
    const changes = {
      addTagIds: this.addTags.map(tag => tag.id), removeTagIds: this.removeTags.map(tag => tag.id),
      markOrganized: this.markOrganized,
    };
    try {
      const result: BulkEditPreviewItem[] = [];
      for (let i = 0; i < this.ids.length; i += PREVIEW_SIZE) {
        const entityIds = this.ids.slice(i, i + PREVIEW_SIZE);
        const { items } = await checkBulkEdit({ entityIds, ...changes }, this.hideNsfw());
        const expected = new Set(entityIds);
        for (const item of items) {
          if (!expected.delete(item.entityId) || (item.willChange && (!item.revision || item.skipped))) {
            throw new Error("Invalid preview");
          }
          result.push(item);
        }
        if (expected.size) throw new Error("Incomplete preview");
        this.processedCount = result.length;
      }
      this.previewItems = result;
      this.checked = changes;
    } catch {
      this.error = "Couldn’t check the full selection. Try previewing again.";
    } finally {
      this.busy = false;
    }
  }

  async apply() {
    if (!this.canApply || !this.checked) return;
    const pending = this.previewItems.flatMap(({ entityId, revision, willChange }) =>
      willChange && revision ? [{ entityId, revision }] : []);
    await this.run({
      operationId: createUuid(), changes: this.checked, pending, changed: [],
      skipped: this.skippedCount, unchanged: this.unchangedCount, undo: false, undone: 0,
    });
  }

  async retry() {
    if (this.canRetry && this.last) await this.run(this.last);
  }

  async undo() {
    if (this.canUndo && this.last) {
      await this.run({ ...this.last, pending: this.last.changed, changed: [], undo: true });
    }
  }

  /** Checkpoint before dispatch and after each acknowledgement, including conflict skips.
   * Retries send the original operation and revision even if a response was lost after commit. */
  private async run(batch: Batch) {
    this.edit();
    this.reviewing = this.busy = true;
    const { operationId, changes, undo, pending } = batch;
    this.totalCount = pending.length;
    this.processedCount = 0;
    this.save(batch);
    const queue = pending.values();
    const worker = async () => {
      for (const target of queue) {
        const { entityId, revision } = target;
        try {
          const result = undo
            ? await undoItem({ operationId, entityId }, this.hideNsfw())
            : await applyItem({ operationId, entityId, revision, ...changes }, this.hideNsfw());
          if (typeof result?.changed !== "boolean" || typeof result.skipped !== "boolean") {
            throw new Error("Missing bulk edit confirmation");
          }
          batch = { ...batch, pending: batch.pending.filter(item => item.entityId !== entityId) };
          if (result.skipped) batch.skipped++;
          else if (!result.changed) batch.unchanged++;
          else if (undo) batch.undone++;
          else batch.changed = [...batch.changed, target];
          this.save(batch);
        } catch { /* Keep this target pending for explicit retry. */ }
        this.processedCount++;
      }
    };
    await Promise.all(Array.from({ length: Math.min(4, pending.length) }, worker));
    clearEntityIndexPageCache();
    this.version++;
    this.busy = false;
  }
}

const context = createOptionalContext<BulkEditor | null>("BulkEditor", null);
export function provideBulkEditor(hideNsfw: () => boolean) {
  const editor = new BulkEditor(hideNsfw);
  context.provide(editor);
  return editor;
}

export function useBulkEditor() {
  return context.use() ?? new BulkEditor();
}
