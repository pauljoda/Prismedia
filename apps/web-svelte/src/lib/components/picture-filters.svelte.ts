import {
  deleteVisualFilters,
  getVisualFilters,
  neutralAdjustments,
  putVisualFilters,
  type VisualFilterAdjustments,
  type VisualFilterState,
} from "$lib/entities/visual-filters";

/** Shared picture preview for a single viewer. A bypass is local to the viewer.
 * Editing always writes to the playing entity, never to an inherited profile. */
export class PictureFilters {
  state = $state.raw<VisualFilterState | null>(null);
  open = $state(false);
  enabled = $state(true);
  saving = $state(false);
  restoring = $state(false);
  error = $state("");
  #draft = $state.raw(neutralAdjustments());
  #initialEnabled = true;
  #retry = $state(0);

  constructor(
    entityId: () => string | undefined | null,
    private hideNsfw: () => boolean = () => true,
  ) {
    $effect(() => {
      const id = entityId();
      // A failed request can be retried without remounting the viewer.
      this.#retry;
      this.state = null;
      this.open = false;
      this.restoring = false;
      this.enabled = true;
      this.saving = false;
      this.error = "";
      if (!id) return;

      const controller = new AbortController();
      const { signal } = controller;
      void getVisualFilters(id, signal, this.hideNsfw()).then(result => {
        if (signal.aborted) return;
        this.state = result;
        this.#draft = result.effective?.adjustments ?? neutralAdjustments();
      }).catch(() => {
        if (!signal.aborted) this.error = "Couldn’t load picture settings.";
      });
      return () => controller.abort();
    });
  }

  retry() {
    this.#retry++;
  }

  get draft() {
    return this.#draft;
  }

  set draft(value: VisualFilterAdjustments) {
    this.#draft = value;
    this.restoring = false;
    this.enabled = true;
    this.error = "";
  }

  get settings(): VisualFilterAdjustments | null {
    if (!this.enabled || !this.state) return null;
    return this.open ? this.draft : this.state.effective?.adjustments ?? null;
  }

  get adjusted(): boolean {
    const values = this.state?.effective?.adjustments;
    return !!values && Object.values(values).some(Boolean);
  }

  get changed(): boolean {
    if (this.restoring) return true;
    const saved = this.state?.effective?.adjustments ?? neutralAdjustments();
    return (Object.keys(saved) as (keyof VisualFilterAdjustments)[]).some(key => this.draft[key] !== saved[key]);
  }

  /** Opening starts a local preview, and dismissing discards it. */
  setOpen(open: boolean) {
    if (this.saving || this.open === open) return;
    if (open) {
      this.#initialEnabled = this.enabled;
      this.#draft = this.state?.effective?.adjustments ?? neutralAdjustments();
      this.restoring = false;
      if (this.state) this.error = "";
    } else if (this.changed) {
      this.enabled = this.#initialEnabled;
    }
    this.open = open;
  }

  /** Preview removal too, so Cancel works for both edits and restores. */
  restore() {
    this.draft = this.state?.inherited?.adjustments ?? neutralAdjustments();
    this.restoring = true;
  }

  async save() {
    const state = this.state;
    if (!state?.canEdit || !this.changed || this.saving) return;
    this.saving = true;
    this.error = "";
    try {
      const result = this.restoring
        ? await deleteVisualFilters(state.entityId, this.hideNsfw())
        : await putVisualFilters(state.entityId, this.draft, this.hideNsfw());
      if (state !== this.state) return;
      this.saving = false;
      this.state = result;
      this.enabled = true;
      this.open = false;
    } catch {
      if (state !== this.state) return;
      this.saving = false;
      this.error = "Couldn’t save picture settings. Try again.";
    }
  }
}
