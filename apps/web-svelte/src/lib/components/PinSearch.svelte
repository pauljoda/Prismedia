<script lang="ts">
  import { Loader2, Pin, RefreshCw } from "@lucide/svelte";
  import { Button, buttonVariants, cn } from "@prismedia/ui-svelte";
  import { tick } from "svelte";
  import NameInputDialog from "./entities/NameInputDialog.svelte";
  import { createSearchPin, listSearchPins, sameSearch, suggestedPinName, type SearchPin } from "$lib/search/pins";
  import type { SearchCriteria } from "$lib/search/search-url";

  let { criteria }: { criteria: SearchCriteria } = $props();
  let pins = $state.raw<SearchPin[] | null>(null);
  let target = $state.raw<SearchCriteria | null>(null);
  let failed = $state(false);
  let retry = $state(0);
  let pinnedLink = $state<HTMLAnchorElement>();
  const pinned = $derived(pins?.find(pin => sameSearch(pin.criteria, criteria)));
  const compact = "min-h-12 sm:min-h-14 sm:px-5 text-base max-sm:w-12 max-sm:px-0";

  // Load once for the page, then match locally as the query and filters change.
  $effect(() => {
    void retry;
    failed = false;
    const controller = new AbortController();
    void listSearchPins(controller.signal).then(items => {
      if (!controller.signal.aborted) pins = items;
    }).catch(() => {
      if (!controller.signal.aborted) failed = true;
    });
    return () => controller.abort();
  });

  async function save(name: string) {
    const search = target;
    if (!search || !pins) return;
    if (name.length > 60) throw new Error("Use 60 characters or fewer.");
    try {
      const created = await createSearchPin(name, search);
      pins = [...pins, created];
    } catch (error) {
      // A lost response can follow a successful save. Check before offering a retry.
      const latest = await listSearchPins().catch(() => null);
      if (latest) pins = latest;
      if (!latest?.some(pin => sameSearch(pin.criteria, search))) {
        if (error instanceof Error && !(error instanceof TypeError)) throw error;
        throw new Error("Couldn’t pin this search. Try again.");
      }
    }
  }

  function close() {
    target = null;
    // On success the original dialog trigger has become a link.
    if (pinned) void tick().then(() => pinnedLink?.focus({ preventScroll: true }));
  }
</script>

{#if pinned}
  <a href={`/#pin-${pinned.id}`} bind:this={pinnedLink} class={cn(buttonVariants({ variant: "secondary" }), compact)}
    title={`Open ${pinned.name} on Home`}>
    <Pin aria-hidden="true" class="fill-current" />
    <span class="max-sm:sr-only">Pinned</span><span class="sr-only"> · Open {pinned.name} on Home</span>
  </a>
{:else if failed}
  <Button variant="outline" class={compact} onclick={() => { retry += 1; }} title="Couldn’t load pinned searches. Retry">
    <RefreshCw aria-hidden="true" /><span class="max-sm:sr-only">Retry<span class="sr-only"> loading pins</span></span>
  </Button>
{:else}
  <Button variant="outline" class={compact} disabled={!pins} aria-haspopup="dialog" title="Pin to Home"
    onclick={() => { target = criteria; }}>
    {#if pins}<Pin aria-hidden="true" />{:else}<Loader2 class="animate-spin motion-reduce:animate-none" aria-hidden="true" />{/if}
    <span class="max-sm:sr-only">Pin to Home</span>
  </Button>
{/if}

<NameInputDialog open={target !== null} title="Pin search to Home" confirmLabel="Pin to Home"
  initialValue={target ? suggestedPinName(target) : ""} placeholder="Shelf name" maxlength={60}
  onConfirm={save} onClose={close} />
