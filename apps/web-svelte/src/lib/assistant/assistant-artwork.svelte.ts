import { SvelteMap } from "svelte/reactivity";
import type { EntityThumbnail } from "$lib/api/generated/model";
import { fetchEntityThumbnails } from "$lib/api/entities";

/**
 * Artwork for Entities the assistant mentions. Lookups made while a reply renders are batched
 * into one thumbnail request per tick, and results are kept for the session so re-rendering a
 * streaming reply never refetches. Belongs to one account: the session clears it on reset.
 */
export class AssistantArtworkCache {
  private readonly entries = new SvelteMap<string, EntityThumbnail | null>();
  private readonly queued = new Set<string>();
  private scheduled = false;
  private revision = 0;

  constructor(private readonly hideNsfw: () => boolean) {}

  /** The Entity's thumbnail, null when it has none, or undefined while loading. */
  get(id: string | null | undefined): EntityThumbnail | null | undefined {
    if (!id) return null;
    if (!this.entries.has(id) && !this.queued.has(id)) {
      this.queued.add(id);
      this.schedule();
    }
    return this.entries.get(id);
  }

  clear() {
    this.revision++;
    this.entries.clear();
    this.queued.clear();
  }

  private schedule() {
    if (this.scheduled) return;
    this.scheduled = true;
    // Runs after the current render, so reading artwork never mutates state mid-render.
    queueMicrotask(() => void this.flush());
  }

  private async flush() {
    this.scheduled = false;
    const ticket = this.revision;
    const ids = [...this.queued];
    if (ids.length === 0) return;
    try {
      const items = await fetchEntityThumbnails(ids, { hideNsfw: this.hideNsfw() });
      if (ticket !== this.revision) return;
      const found = new Map(items.map((item) => [item.id, item]));
      for (const id of ids) this.entries.set(id, found.get(id) ?? null);
    } catch {
      if (ticket !== this.revision) return;
      for (const id of ids) this.entries.set(id, null);
    } finally {
      if (ticket === this.revision) for (const id of ids) this.queued.delete(id);
    }
  }
}
