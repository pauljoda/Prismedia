<script lang="ts">
  import { BookOpen, Heart, Headphones, Play, Star } from "@lucide/svelte";
  import { Button, Popover, ToggleButton, buttonVariants, cn } from "@prismedia/ui-svelte";
  import { type EntityCard } from "$lib/api/entities";
  import { updateEntityFlags, updateEntityRating } from "$lib/api/entity-mutations";
  import { isCollectionEntityType } from "$lib/collections/models";
  import MusicPageActions from "$lib/components/MusicPageActions.svelte";
  import StarRatingPicker from "$lib/components/StarRatingPicker.svelte";
  import AddToCollectionMenu from "$lib/components/entities/AddToCollectionMenu.svelte";
  import EntityThumbnail from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import { describeActivity } from "$lib/entities/home-activity";
  import { resumeFromHome } from "$lib/entities/home-resume";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { CAPABILITY_KIND, ENTITY_KIND, displayNameForEntityKind } from "$lib/entities/entity-codes";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { clearEntityShelfCache } from "$lib/entities/shelf-cache";

  let { card, source, onUpdate }: {
    card: EntityThumbnailCard;
    source: EntityCard;
    onUpdate: (item: EntityCard) => void;
  } = $props();

  let busy = $state(false);
  let ratingOpen = $state(false);
  let error = $state("");
  const isAlbum = $derived(source.kind === ENTITY_KIND.audioLibrary);
  const KindIcon = $derived(entityKindIcon(source.kind));
  const rating = $derived(Number(source.rating) || null);
  const activity = $derived(card.href && source.hasSourceMedia ? describeActivity({ item: source, href: card.href }) : null);
  const action = $derived(activity?.percent ? activity.action : activity?.reading ? "Read" : activity?.listening ? "Listen" : "Play");
  const heart = $derived(source.isFavorite ? "Remove from favorites" : "Add to favorites");
  // The interactive rating replaces the thumbnail's read-only corner badge.
  const artwork = $derived({
    ...card,
    meta: [],
    entity: { ...card.entity, capabilities: card.entity.capabilities.filter(c => c.kind !== CAPABILITY_KIND.rating) },
  });

  async function save(change: { rating: number | null } | { isFavorite: boolean }) {
    if (busy) return;
    busy = true;
    error = "";
    const item = source;
    try {
      if ("rating" in change) await updateEntityRating(item.id, change.rating);
      else await updateEntityFlags(item.id, change);
      clearEntityShelfCache();
      onUpdate({ ...item, ...change });
    } catch (reason) {
      error = reason instanceof Error ? reason.message : "Could not save changes.";
    } finally {
      busy = false;
    }
  }

  async function play() {
    if (!card.href || busy) return;
    busy = true;
    error = "";
    try {
      await resumeFromHome(source, card.href);
    } catch {
      error = "Could not open this title.";
    } finally {
      busy = false;
    }
  }
</script>

<div class="min-w-0">
  <EntityThumbnail card={artwork} artworkReactive={false} interactive={!!card.href}>
    {#snippet subtitleContent()}
      <span class="flex items-center gap-1.5 text-caption text-text-secondary">
        <span style:color={entityAccentForKind(source.kind).primary}><KindIcon class="size-icon-sm" aria-hidden="true" /></span>
        {isAlbum ? "Album" : displayNameForEntityKind(source.kind)}
      </span>
    {/snippet}
  </EntityThumbnail>
  <div role="group" aria-label={`Actions for ${source.title}`} class="-mx-1 mt-1 flex flex-wrap items-center text-text-secondary">
    <ToggleButton variant="default" size="sm" class="size-control-sm p-0 data-[state=on]:bg-transparent data-[state=on]:text-error-text"
      title={heart} aria-label={`${heart} · ${source.title}`} disabled={busy}
      bind:pressed={() => source.isFavorite, value => void save({ isFavorite: value })}>
      <Heart class={source.isFavorite ? "fill-current" : ""} />
    </ToggleButton>
    <Popover.Root bind:open={ratingOpen}>
      <Popover.Trigger class={cn(buttonVariants({ variant: "ghost", size: "sm" }), "gap-1 px-1.5 tabular-nums")}
        disabled={busy} aria-label={`Rate ${source.title}, ${rating ? rating + " out of 5" : "unrated"}`} title="Rate">
        <Star class={rating ? "fill-current" : ""} />{rating ?? ""}
      </Popover.Trigger>
      <Popover.Content class="w-fit p-2">
        <StarRatingPicker value={rating} ariaLabelPrefix={`Rate ${source.title}`} disabled={busy}
          onChange={value => { ratingOpen = false; void save({ rating: value }); }} />
        {#if rating}
          <Button size="sm" variant="ghost" class="w-full" disabled={busy}
            onclick={() => { ratingOpen = false; void save({ rating: null }); }}>Clear rating</Button>
        {/if}
      </Popover.Content>
    </Popover.Root>
    <div class="ml-auto flex min-w-0 flex-wrap items-center">
      {#if (isAlbum || source.kind === ENTITY_KIND.musicArtist) && source.hasSourceMedia && !source.isWanted}
        <MusicPageActions cards={[card]} quickPlayTitle={source.title} />
      {:else if activity && !activity.detailsOnly}
        <Button variant="ghost" size="icon-sm" title={action} aria-label={`${action} ${source.title}`} disabled={busy} onclick={play}>
          {#if activity.reading}<BookOpen />{:else if activity.listening}<Headphones />{:else}<Play />{/if}
        </Button>
      {/if}
      {#if isCollectionEntityType(source.kind)}
        <AddToCollectionMenu compact items={[{ entityId: source.id, entityType: source.kind }]} />
      {/if}
    </div>
  </div>
  {#if error}<p class="text-sm text-error-text" role="alert">{error}</p>{/if}
</div>
