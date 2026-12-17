import { SvelteMap } from "svelte/reactivity";
import type { EntityCard } from "$lib/api/entities";

interface SelectedPhoto {
  photo: EntityCard;
  date: string | null;
}

/** The photos picked on the Photos page. Picks stay while their photos are scrolled out of view. */
export class PhotoSelection {
  /** Whether a tap picks a photo instead of opening it. */
  active = $state(false);

  private readonly pendingDays = new SvelteMap<string | null, symbol>();
  private readonly selected = new SvelteMap<string, SelectedPhoto>();
  private readonly countByDay = $derived.by(() => {
    const counts = new Map<string | null, number>();
    for (const { date } of this.selected.values()) counts.set(date, (counts.get(date) ?? 0) + 1);
    return counts;
  });

  readonly photos = $derived([...this.selected.values()].map(({ photo }) => photo));
  readonly ids = $derived([...this.selected.keys()]);

  has(id: string): boolean {
    return this.selected.has(id);
  }

  countOn(date: string | null): number {
    return this.countByDay.get(date) ?? 0;
  }

  /** Adds photos of one day to the selection, or takes them out of it. */
  set(photos: readonly EntityCard[], date: string | null, selected: boolean): void {
    for (const photo of photos) {
      if (selected) this.selected.set(photo.id, { photo, date });
      else this.selected.delete(photo.id);
    }
    if (selected) this.active = true;
  }

  loadingDay(date: string | null): boolean {
    return this.pendingDays.has(date);
  }

  /** Select a day without letting a late response restore a cleared selection. Deselecting is local. */
  async setDay(date: string | null, selected: boolean, read: () => Promise<EntityCard[]>): Promise<void> {
    if (!selected) {
      this.pendingDays.delete(date);
      for (const [id, entry] of this.selected) {
        if (entry.date === date) this.selected.delete(id);
      }
      return;
    }
    const request = Symbol();
    this.pendingDays.set(date, request);
    try {
      const photos = await read();
      if (this.pendingDays.get(date) === request) this.set(photos, date, true);
    } catch (error) {
      if (this.pendingDays.get(date) === request) throw error;
    } finally {
      if (this.pendingDays.get(date) === request) this.pendingDays.delete(date);
    }
  }

  /** Applies a saved change to the selected photos. */
  update(change: Partial<EntityCard>): void {
    for (const [id, entry] of this.selected) {
      this.selected.set(id, { ...entry, photo: { ...entry.photo, ...change } });
    }
  }

  clear(): void {
    this.pendingDays.clear();
    this.selected.clear();
  }

  /** Empties the selection and returns to opening photos on tap. */
  close(): void {
    this.clear();
    this.active = false;
  }
}
