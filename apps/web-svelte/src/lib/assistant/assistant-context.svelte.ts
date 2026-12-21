import { untrack } from "svelte";
import type { AssistantContextRef } from "$lib/api/generated/model";
import { createOptionalContext } from "$lib/utils/context";

export const MAX_CONTEXT_ITEMS = 8;

/** The Entity a page is showing, offered to the assistant as context for the next message. */
export interface AssistantContextEntity {
  id: string;
  kind: string;
  title: string;
}

/**
 * What the user is looking at. Detail pages publish their Entity and players their position;
 * the chat freezes a snapshot when a message is sent so later navigation never rewrites it.
 */
export class AssistantContextStore {
  entity = $state.raw<AssistantContextEntity | null>(null);
  private selected = $state.raw<AssistantContextEntity[]>([]);
  private excludedPageId = $state<string | null>(null);
  private position = $state.raw<(() => number | null) | null>(null);
  private carried = $state.raw<{ entity: AssistantContextEntity | null; seconds: number | null; path: string } | null>(null);

  /** Carry context to full-page chat in memory only, without putting titles or playheads in a URL. */
  carry(path: string, include: boolean) {
    this.carried = { entity: include ? this.entity : null, seconds: include ? this.positionSeconds() : null, path };
  }

  clearCarried() { this.carried = null; }
  get current() { return this.entity ?? this.carried?.entity ?? null; }
  get sourcePath() { return this.carried?.path ?? null; }

  get includePage() {
    const page = this.current;
    return !!page && this.excludedPageId !== page.id &&
      (this.selected.length < MAX_CONTEXT_ITEMS || this.selected.some(item => item.id === page.id));
  }

  /** Keep manual selections across navigation, with the playing title first and never duplicated. */
  get pending(): AssistantContextEntity[] {
    const page = this.current;
    return page && this.includePage ? [page, ...this.selected.filter(item => item.id !== page.id)] : this.selected;
  }

  get playhead() { return this.includePage ? this.positionSeconds() : null; }

  add(item: AssistantContextEntity) {
    if (this.pending.length >= MAX_CONTEXT_ITEMS || this.pending.some(entry => entry.id === item.id)) return;
    if (this.current?.id === item.id) this.excludedPageId = null;
    this.selected = [...this.selected, { id: item.id, kind: item.kind, title: item.title }];
  }

  remove(id: string) {
    if (this.current?.id === id) this.excludedPageId = id;
    this.selected = this.selected.filter(entry => entry.id !== id);
  }

  clearSelection() {
    this.selected = [];
    this.excludedPageId = null;
  }

  /** Send identifiers only. The server resolves trusted details and checks visibility again. */
  take(): AssistantContextRef | null {
    const [first, ...rest] = this.pending;
    const positionSeconds = this.playhead;
    this.selected = [];
    return first ? { entityId: first.id, route: null, positionSeconds, additionalEntityIds: rest.map(item => item.id) } : null;
  }

  /** Publishes the on-screen Entity. Returns a cleanup that clears it only if it is still current. */
  publish(entity: AssistantContextEntity) {
    if (untrack(() => this.excludedPageId) !== entity.id) this.excludedPageId = null;
    this.entity = entity;
    return () => {
      if (this.entity === entity) this.entity = null;
    };
  }

  /** Registers a playback position source for the current Entity. */
  trackPosition(read: () => number | null) {
    this.position = read;
    return () => {
      if (this.position === read) this.position = null;
    };
  }

  /** The current playback position in whole seconds, when a player reported one. */
  positionSeconds(): number | null {
    const value = this.position?.() ?? (!this.entity ? this.carried?.seconds : null);
    return value != null && Number.isFinite(value) && value > 0 ? Math.floor(value) : null;
  }
}

const ctx = createOptionalContext<AssistantContextStore | null>("AssistantContext", null);

export function provideAssistantContext(): AssistantContextStore {
  const store = new AssistantContextStore();
  ctx.provide(store);
  return store;
}

/** Returns the shared context store, or null outside the app shell (for example in tests). */
export const useAssistantContext = ctx.use;
