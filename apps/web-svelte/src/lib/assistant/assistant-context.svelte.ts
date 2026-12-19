import { createOptionalContext } from "$lib/utils/context";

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
  private position: (() => number | null) | null = null;

  /** Publishes the on-screen Entity. Returns a cleanup that clears it only if it is still current. */
  publish(entity: AssistantContextEntity) {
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
    const value = this.position?.();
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
