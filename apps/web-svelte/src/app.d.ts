// See https://svelte.dev/docs/kit/types#app.d.ts
// for information about these interfaces
import "vidstack/svelte";
import type { NsfwMode } from "$lib/nsfw/cookie";
import type { AuthUser } from "$lib/api/auth";
import type { RequestPreview } from "$lib/requests/request-preview";

declare global {
  namespace App {
    // interface Error {}
    // interface Locals {}
    interface PageData {
      initialCollapsed?: boolean;
      initialNsfwMode?: NsfwMode;
      user?: AuthUser | null;
      needsSetup?: boolean;
    }
    interface PageState {
      /** Entity chosen with Home's Resume action, separate from normal detail navigation. */
      homeResumeId?: string;
      episodePlay?: { id: string; startOver: boolean };
      /** What the search result already showed, so the request page opens on it. */
      requestPreview?: RequestPreview;
    }
    // interface Platform {}
  }
}

export {};
