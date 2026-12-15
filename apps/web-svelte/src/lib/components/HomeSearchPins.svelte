<script lang="ts">
  import { onMount, tick } from "svelte";
  import { Ellipsis, Pencil, Pin, PinOff } from "@lucide/svelte";
  import { Button, DropdownMenu, Skeleton, buttonVariants } from "@prismedia/ui-svelte";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { deleteSearchPin, fetchPinCards, listSearchPins, renameSearchPin, type SearchPin } from "$lib/search/pins";
  import { searchHref } from "$lib/search/search-url";
  import ConfirmDialog from "./entities/ConfirmDialog.svelte";
  import EntityShelf from "./entities/EntityShelf.svelte";
  import NameInputDialog from "./entities/NameInputDialog.svelte";

  interface Shelf {
    pin: SearchPin;
    cards: EntityThumbnailCard[] | null;
    failed: boolean;
  }

  let { hideNsfw }: { hideNsfw: boolean } = $props();
  let shelves = $state<Shelf[]>([]);
  let listFailed = $state(false);
  let renaming = $state.raw<SearchPin | null>(null);
  let removing = $state.raw<SearchPin | null>(null);
  let read: AbortController;
  let retryShelf: (row: Shelf) => void;
  let revision = 0;
  let restored = false;

  onMount(() => {
    void refresh();
    function whenVisible() {
      if (document.visibilityState === "visible") void refresh();
    }
    function whenRestored(event: PageTransitionEvent) {
      if (event.persisted) void refresh();
    }
    document.addEventListener("visibilitychange", whenVisible);
    window.addEventListener("pageshow", whenRestored);
    return () => {
      read.abort();
      document.removeEventListener("visibilitychange", whenVisible);
      window.removeEventListener("pageshow", whenRestored);
    };
  });

  async function refresh() {
    read?.abort();
    read = new AbortController();
    const { signal } = read;
    const started = revision;
    listFailed = false;
    try {
      const pins = await listSearchPins(signal);
      if (signal.aborted) return;
      // A delayed list must not resurrect a shelf removed or renamed during the request.
      if (started !== revision) return void refresh();
      const previous = new Map(shelves.filter(row => !row.failed).map(row => [row.pin.id, row.cards]));
      shelves = pins.map(pin => ({ pin, cards: previous.get(pin.id) ?? null, failed: false }));
    } catch {
      if (!signal.aborted) {
        shelves = [];
        listFailed = true;
      }
      return;
    }

    // Each preview can expand into several related queries. Keep two previews in flight.
    const queue = [...shelves];
    let active = 0;
    function work() {
      while (!signal.aborted && active < 2) {
        const row = queue.shift();
        if (!row) return;
        active++;
        void loadShelf(row, signal).finally(() => {
          active--;
          work();
        });
      }
    }
    retryShelf = row => {
      row.cards = null;
      queue.unshift(row);
      work();
    };
    work();
  }

  async function loadShelf(row: Shelf, signal: AbortSignal) {
    row.failed = false;
    try {
      const cards = await fetchPinCards(row.pin, hideNsfw, signal);
      if (!signal.aborted) row.cards = cards;
    } catch {
      if (!signal.aborted) {
        row.cards = [];
        row.failed = true;
      }
    }
    if (restored || signal.aborted || !location.hash.startsWith("#pin-")) return;
    const target = shelves.findIndex(shelf => "#pin-" + shelf.pin.id === location.hash);
    if (target < 0 || shelves.slice(0, target + 1).some(shelf => shelf.cards === null)) return;
    await tick();
    if (!restored && !signal.aborted) {
      restored = true;
      document.getElementById(location.hash.slice(1))?.scrollIntoView({ block: "start" });
    }
  }

  async function rename(name: string) {
    if (!renaming || name === renaming.name) return;
    if (name.length > 60) throw new Error("Use 60 characters or fewer.");
    const renamed = await renameSearchPin(renaming.id, name);
    revision++;
    const row = shelves.find(shelf => shelf.pin.id === renamed.id);
    if (row) row.pin = renamed;
  }

  async function remove() {
    if (!removing) return;
    const id = removing.id;
    await deleteSearchPin(id);
    revision++;
    shelves = shelves.filter(shelf => shelf.pin.id !== id);
  }
</script>

{#if listFailed}
  <div class="flex items-center gap-2 px-3 text-sm text-muted-foreground" role="status">
    Pinned searches couldn’t refresh. <Button variant="ghost" size="sm" onclick={refresh}>Retry</Button>
  </div>
{/if}

{#each shelves as row (row.pin.id)}
  {@const pin = row.pin}
  <div id={"pin-" + pin.id} class="min-w-0 scroll-mt-20">
    {#if row.cards === null}
      <div class="space-y-3 px-3" aria-busy="true" aria-label={`Loading ${pin.name}`}>
        <Skeleton class="h-6 w-40" />
        <Skeleton class="h-44 w-full" />
      </div>
    {:else}
      <EntityShelf home label={pin.name} icon={Pin} cards={row.cards} href={searchHref(pin.criteria)} sizing="height" restoreKey={pin.id}>
        {#snippet headerAccessory()}
          <DropdownMenu.Root>
            <DropdownMenu.Trigger aria-label={`Actions for ${pin.name}`} class={buttonVariants({ variant: "ghost", size: "icon-sm" })}>
              <Ellipsis aria-hidden="true" />
            </DropdownMenu.Trigger>
            <DropdownMenu.Content align="end" onCloseAutoFocus={event => { if (renaming || removing) event.preventDefault(); }}>
              <DropdownMenu.Group>
                <DropdownMenu.Item onSelect={() => { renaming = pin; }}><Pencil />Rename</DropdownMenu.Item>
                <DropdownMenu.Item onSelect={() => { removing = pin; }}><PinOff />Remove from Home</DropdownMenu.Item>
              </DropdownMenu.Group>
            </DropdownMenu.Content>
          </DropdownMenu.Root>
        {/snippet}
      </EntityShelf>
      {#if row.failed}
        <div role="status" class="flex items-center gap-2 px-3 text-sm text-muted-foreground">
          This search couldn’t load.
          <Button variant="ghost" size="sm" onclick={() => retryShelf(row)}>Retry</Button>
        </div>
      {:else if !row.cards.length}
        <p class="px-3 text-sm text-muted-foreground">Nothing matches this search right now.</p>
      {/if}
    {/if}
  </div>
{/each}

<NameInputDialog
  open={renaming !== null}
  title="Rename shelf" placeholder="Shelf name"
  initialValue={renaming?.name}
  maxlength={60}
  confirmLabel="Rename"
  onConfirm={rename}
  onClose={() => (renaming = null)}
/>
<ConfirmDialog
  open={removing !== null}
  title="Remove from Home?"
  message={`Remove “${removing?.name}” from your pinned searches? All media stays in your library.`}
  confirmLabel="Remove"
  onConfirm={remove}
  onClose={() => (removing = null)}
/>
