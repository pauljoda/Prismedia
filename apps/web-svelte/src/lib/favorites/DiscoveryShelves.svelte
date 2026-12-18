<script lang="ts">
  import { Sparkles } from "@lucide/svelte";
  import { Button, Toggle, buttonVariants } from "@prismedia/ui-svelte";
  import type { EntityCard } from "$lib/api/entities";
  import type { PersonalDiscovery } from "$lib/api/generated/model";
  import { getPersonalDiscovery } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import EntityShelf from "$lib/components/entities/EntityShelf.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { useSession } from "$lib/stores/session.svelte";
  import { personalCards, PERSONAL_VIEW } from "./favorites";
  import { discoveryOnHome, setDiscoveryOnHome } from "./preferences";
  import PersonalCard from "./PersonalCard.svelte";

  let { hideNsfw, home = false }: { hideNsfw: boolean; home?: boolean } = $props();
  const session = useSession();
  const userId = $derived(session.user?.id);
  let visible = $state(false);
  let saveFailed = $state(false);
  let retry = $state(0);
  let loading = $state(true);
  let failed = $state(false);
  let rows = $state.raw<{ title: string; cards: EntityThumbnailCard[] }[]>([]);
  let sources = $state.raw(new Map<string, EntityCard>());

  function toggle(enabled: boolean) {
    if (!userId) return;
    saveFailed = !setDiscoveryOnHome(userId, enabled);
    if (!saveFailed) visible = enabled;
  }

  $effect(() => {
    void retry;
    rows = [];
    sources = new Map();
    failed = false;
    saveFailed = false;
    const enabled = !!userId && discoveryOnHome(userId);
    visible = enabled;
    if (!userId || (home && !enabled)) return;
    const controller = new AbortController();
    loading = true;
    void read(hideNsfw, controller.signal);
    return () => controller.abort();
  });

  async function read(hidden: boolean, signal: AbortSignal) {
    try {
      const result = await getPersonalDiscovery({ hideNsfw: hidden }, { signal });
      const { shelves } = unwrapGenerated<PersonalDiscovery>(result, "Could not load discovery.");
      const items = shelves.flatMap(shelf => shelf.items);
      const cards = await personalCards(items, hidden);
      if (signal.aborted) return;
      sources = new Map(items.map(item => [item.id, item]));
      const byId = new Map(cards.map(card => [card.entity.id, card]));
      rows = shelves.map(shelf => ({
        title: shelf.title,
        cards: shelf.items.flatMap(item => {
          const card = byId.get(item.id);
          return card?.href ? [card] : [];
        }),
      })).filter(row => row.cards.length);
    } catch {
      if (!signal.aborted) failed = true;
    } finally {
      if (!signal.aborted) loading = false;
    }
  }
</script>

{#if !home}
  <div class="flex flex-wrap items-center justify-between gap-3 text-sm text-text-secondary">
    <p>Based on your favorites and ratings in this library.</p>
    <div class="flex items-center gap-2">
      Show on Home
      <Toggle ariaLabel="Show on Home" checked={visible} onchange={toggle} />
    </div>
  </div>
  {#if saveFailed}<p role="alert" class="text-sm text-error-text">Could not save your preference on this device.</p>{/if}
  {#if failed}
    <StatePlaceholder icon={Sparkles} title="Could not load discovery">
      <Button variant="secondary" size="sm" onclick={() => retry++}>Retry</Button>
    </StatePlaceholder>
  {:else if loading}
    <StatePlaceholder busy icon={Sparkles} title="Looking for recommendations" />
  {:else if !rows.length}
    <StatePlaceholder icon={Sparkles} title="No suggestions yet" description="Favorite a title or rate it highly to find related items in your library.">
      <a href="/search" class={buttonVariants({ size: "sm", variant: "secondary" })}>Explore library</a>
    </StatePlaceholder>
  {/if}
{/if}

{#each rows as row, index (index)}
  {#if home}
    <EntityShelf home label={row.title} cards={row.cards} sizing="height" icon={Sparkles}
      href={`/favorites?view=${PERSONAL_VIEW.discover}`} />
  {:else}
    <EntityShelf label={row.title} cards={row.cards} sizing="height" restoreKey={`discover-${index}`}>
      {#snippet item(card)}
        {@const source = sources.get(card.entity.id)}
        {#if source}
          <PersonalCard {source} {card} onUpdate={changed => sources = new Map(sources).set(changed.id, changed)} />
        {/if}
      {/snippet}
    </EntityShelf>
  {/if}
{/each}
