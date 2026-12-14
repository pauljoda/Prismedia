import { onMount } from "svelte";
import { fetchAccessibleLibraryRoots } from "$lib/api/settings";
import { useNsfw } from "$lib/nsfw/store.svelte";

/** The libraries with images that the viewer can choose from. Create it while a component initializes. */
export class ImageLibraries {
  /** Every library, or null until they have loaded. */
  all = $state.raw<{ id: string; label: string; isNsfw: boolean }[] | null>(null);

  private readonly nsfw = useNsfw();

  readonly visible = $derived((this.all ?? []).filter((library) => this.nsfw.mode !== "off" || !library.isNsfw));

  constructor(enabled = true) {
    if (!enabled) return;
    onMount(() => {
      void fetchAccessibleLibraryRoots()
        .then((roots) => (this.all = roots.filter((root) => root.scanImages)))
        .catch(() => {
          // Without the list the page still works; only the library choice is missing.
        });
    });
  }
}
