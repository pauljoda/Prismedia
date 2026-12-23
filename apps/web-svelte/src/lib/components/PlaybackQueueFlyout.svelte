<script lang="ts">
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { entityPaper } from "$lib/entities/entity-paper";
  import type { Snippet } from "svelte";
  import { ArrowDown, ArrowUp, Ellipsis, ListMusic, ListStart, Minus, X } from "@lucide/svelte";
  import { Button, DialogBase, DropdownMenu, buttonVariants } from "@prismedia/ui-svelte";
  import { resolveAudioArtist, resolveAudioArtwork, useAudioPlayback, type AudioQueueEntry } from "$lib/stores/audio-playback.svelte";
  import { formatDuration } from "$lib/utils/format";
  import SavePlaylistForm from "./collections/SavePlaylistForm.svelte";
  import type { AudioTrackListItemDto } from "$lib/entities/media-view-models";
  import AudioTimeline from "./AudioTimeline.svelte";

  interface Props {
    onJumpTo: (entry: AudioQueueEntry) => void;
    onClose: () => void;
    transport: Snippet;
    preferences: Snippet;
    title: string;
    subtitle: string;
  }

  let { onJumpTo, onClose, transport, preferences, title, subtitle }: Props = $props();
  const playback = useAudioPlayback()!;
  const upcoming = $derived(playback.upNextEntries);
  const earlier = $derived(playback.canEditQueue ? playback.order.slice(0, playback.position).map((index, orderIndex) => ({
    key: String(index), track: playback.queue[index]!, orderIndex, chapter: null,
  })).reverse() : []);
  let history = $state(false);
  const showEarlier = $derived(history && earlier.length > 0);
  const entries = $derived(showEarlier ? earlier : upcoming);
  const cover = $derived(resolveAudioArtwork(playback.currentTrack, playback.context));
  let confirming = $state(false);
  let playlist = $state.raw<AudioTrackListItemDto[]>();

  function savePlaylist() {
    // Snapshot Up Next before the dialog so advancing playback cannot change the membership.
    playlist = playback.order.slice(playback.position).map(index => playback.queue[index]!);
  }

  // Each row owns a menu. Mount long queues progressively while keeping the entire order editable.
  const pageSize = 50;
  let visibleCount = $state(pageSize);
  let more = $state<HTMLLIElement | null>(null);
  $effect(() => {
    if (!more || typeof IntersectionObserver === "undefined") return;
    const observer = new IntersectionObserver(([entry]) => {
      if (entry?.isIntersecting) visibleCount += pageSize;
    }, { root: more.parentElement, rootMargin: "300px" });
    observer.observe(more);
    return () => observer.disconnect();
  });

  function duration(entry: AudioQueueEntry) {
    if (!entry.chapter) return entry.track.duration;
    return entry.chapter.endSeconds == null ? null : entry.chapter.endSeconds - entry.chapter.startSeconds;
  }
</script>

<DialogBase.Content showCloseButton={false} class="queue-dialog z-[80] gap-0 overflow-hidden p-0 sm:max-w-none"
  style={entityPaper(ENTITY_KIND.audioLibrary).style}>
  <div class="queue-view">
    <div class="now">
      <div class="now-head">
        <DialogBase.Title class="text-base font-semibold">Now playing</DialogBase.Title>
        <div class="ml-auto">{@render preferences()}</div>
        <Button variant="ghost" size="icon" aria-label="Close queue" onclick={onClose}><X /></Button>
      </div>
      <div class="feature">
        <img class="cover" src={cover} alt="" />
        <div class="labels">
          <h2>{title}</h2>
          <DialogBase.Description class="text-sm text-text-secondary">{subtitle}</DialogBase.Description>
        </div>
      </div>
      <div class="now-controls">
        {#key playback.position}<AudioTimeline />{/key}
        {@render transport()}
      </div>
    </div>
    <section class="queue" aria-label="Queue">
      {#if playlist}
        <SavePlaylistForm tracks={playlist} context={playback.context} onBack={() => playlist = undefined} {onClose} />
      {:else}
      <div class="queue-head">
        {#if confirming && upcoming.length}
          <span class="text-sm font-medium">Clear {upcoming.length} upcoming {upcoming.length === 1 ? "track" : "tracks"}?</span>
          <div class="flex gap-1">
            <Button variant="ghost" size="sm" onclick={() => confirming = false}>Cancel</Button>
            <Button variant="danger" size="sm" aria-label="Clear upcoming"
              onclick={() => { playback.clearUpcoming(); confirming = false; }}>Clear</Button>
          </div>
        {:else}
          <div class="flex items-center gap-1">
            <Button variant="ghost" aria-pressed={!showEarlier} class="queue-tab" onclick={() => history = false}>
              Up next <span>{upcoming.length}</span>
            </Button>
            {#if earlier.length}
              <Button variant="ghost" aria-pressed={showEarlier} class="queue-tab" onclick={() => history = true}>
                Earlier <span>{earlier.length}</span>
              </Button>
            {/if}
          </div>
          {#if playback.canEditQueue && !showEarlier}
            <div class="flex items-center gap-1">
              <Button variant="ghost" size="icon" aria-label="Save as playlist" title="Save as playlist" onclick={savePlaylist}>
                <ListMusic />
              </Button>
              {#if upcoming.length}
                <Button variant="ghost" size="sm" class="text-text-muted" onclick={() => confirming = true}>Clear</Button>
              {/if}
            </div>
          {/if}
        {/if}
      </div>
      {#key showEarlier}
        <ol class="entries">
          {#each entries.slice(0, visibleCount) as entry, index (entry.key)}
            {@const track = entry.track}
            {@const name = entry.chapter?.title ?? track.title}
            {@const artist = resolveAudioArtist(track, playback.context).name}
            <li>
              <Button variant="ghost" class="queue-song" aria-label={`Play ${name}`}
                onclick={() => { onJumpTo(entry); history = false; confirming = false; }}>
                <img loading="lazy" alt="" src={resolveAudioArtwork(track, playback.context)} />
                <span class="labels">
                  <span class="block text-sm font-medium">{name}</span>
                  {#if artist && !entry.chapter}<span class="block text-xs text-text-muted">{artist}</span>{/if}
                </span>
                <span class="tabular-nums text-xs text-text-muted">{formatDuration(duration(entry)) ?? ""}</span>
              </Button>
              {#if playback.canEditQueue && !showEarlier}
                <DropdownMenu.Root>
                  <DropdownMenu.Trigger aria-label={`Queue actions for ${name}`}
                    class={buttonVariants({ variant: "ghost", size: "icon" })}>
                    <Ellipsis />
                  </DropdownMenu.Trigger>
                  <DropdownMenu.Content align="end" class="z-[90]">
                    {#if index > 0}
                      <DropdownMenu.Item onSelect={() => playback.moveUpcoming(entry.orderIndex, playback.position + 1)}>
                        <ListStart />Play next
                      </DropdownMenu.Item>
                      <DropdownMenu.Item onSelect={() => playback.moveUpcoming(entry.orderIndex, entry.orderIndex - 1)}>
                        <ArrowUp />Move up
                      </DropdownMenu.Item>
                    {/if}
                    {#if index < upcoming.length - 1}
                      <DropdownMenu.Item onSelect={() => playback.moveUpcoming(entry.orderIndex, entry.orderIndex + 1)}>
                        <ArrowDown />Move down
                      </DropdownMenu.Item>
                    {/if}
                    <DropdownMenu.Item onSelect={() => playback.removeUpcoming(entry.orderIndex)}>
                      <Minus />Remove from queue
                    </DropdownMenu.Item>
                  </DropdownMenu.Content>
                </DropdownMenu.Root>
              {/if}
            </li>
          {:else}
            <li class="justify-center py-10 text-sm text-text-muted">Nothing up next</li>
          {/each}
          {#if entries.length > visibleCount}
            {#key visibleCount}
              <li bind:this={more}>
                <Button variant="ghost" class="w-full" onclick={() => visibleCount += pageSize}>Show more</Button>
              </li>
            {/key}
          {/if}
        </ol>
      {/key}
      {/if}
    </section>
  </div>
</DialogBase.Content>

<style>
  :global([data-slot="dialog-content"].queue-dialog) {
    width: 100%;
    max-width: none;
    height: 100dvh;
    border-radius: 0;
    grid-template-rows: minmax(0, 1fr);
    grid-template-columns: minmax(0, 1fr);
    background: var(--color-surface-1);
  }
  .queue-view {
    display: grid;
    grid-template-rows: fit-content(61dvh) minmax(0, 1fr);
    min-height: 0;
    padding-block: env(safe-area-inset-top) env(safe-area-inset-bottom);
  }
  .now {
    display: grid;
    align-content: start;
    min-height: 0;
    grid-template-rows: auto minmax(0, auto) auto;
    grid-template-columns: minmax(0, 1fr);
    gap: .65rem;
    padding: .65rem 1.25rem 1rem;
    background: var(--paper-grain) 0 0 / 256px var(--entity-deep);
    box-shadow: var(--shadow-elevated);
  }
  .now-head, .queue-head, .feature, li {
    display: flex;
    align-items: center;
    gap: .5rem;
  }
  .now-head, .queue-head { justify-content: space-between; }
  .now-head :global([data-slot="dialog-title"]) { min-width: 0; }
  .feature { gap: 1rem; min-height: 0; overflow-y: auto; }
  .cover {
    width: 25%;
    aspect-ratio: 1;
    border-radius: var(--radius-md);
    object-fit: cover;
  }
  .labels { flex: 1; min-width: 0; overflow-wrap: anywhere; white-space: normal; }
  h2 {
    margin-bottom: .25rem;
    font: 600 1.125rem/1.15 var(--font-heading);
    letter-spacing: -.025em;
  }
  .now-controls :global(.transport) {
    width: 100%;
    justify-content: space-evenly;
    margin-top: .25rem;
  }
  .now-controls :global(.transport button) { width: 2.75rem; height: 2.75rem; }
  .now-controls :global(.transport button svg) { width: 1.2rem; height: 1.2rem; }
  .now-controls :global(.transport .play-toggle) { width: 3.25rem; height: 3.25rem; }
  .queue {
    min-height: 0;
    display: flex;
    flex-direction: column;
    border-top: 1px solid var(--color-border-subtle);
  }
  .queue-head {
    padding: .75rem;
    flex-wrap: wrap;
    border-bottom: 1px solid var(--color-border-subtle);
  }
  .queue-head :global(.queue-tab) { padding-inline: .5rem; color: var(--color-text-muted); }
  .queue-head :global(.queue-tab[aria-pressed=true]) {
    color: var(--color-text-primary);
    font-weight: 600;
    background: var(--color-surface-2);
  }
  .queue-head :global(.queue-tab span) { font: 500 var(--text-caption)/1 var(--font-body); color: var(--color-text-muted); }
  .entries { overflow-y: auto; overscroll-behavior: contain; padding: 0 .75rem; }
  li + li { border-top: 1px solid var(--color-border-subtle); }
  li { padding-block: .25rem; }
  li :global(.queue-song) {
    height: auto;
    min-width: 0;
    flex: 1;
    gap: .75rem;
    padding: .5rem;
    text-align: start;
  }
  .entries img {
    width: 2.625rem;
    aspect-ratio: 1;
    object-fit: cover;
    border-radius: var(--radius-xs);
  }
  @media (min-width: 44rem), (orientation: landscape) {
    .queue-view {
      grid-template-rows: minmax(0, 1fr);
      grid-template-columns: 1fr 1.15fr;
    }
    .now {
      grid-template-rows: auto minmax(0, 1fr) auto;
      padding: 1rem 2rem 2rem;
    }
    .queue { border-top: none; border-left: 1px solid var(--color-border-subtle); }
    .feature {
      flex-direction: column;
      justify-content: safe center;
      align-items: center;
      text-align: center;
    }
    .feature .labels { flex: none; width: 100%; }
    h2 { font-size: 1.5rem; }
    .cover { width: min(92%, 41dvh); flex-shrink: 0; border-radius: var(--radius-lg); }
  }
  @media (min-width: 50rem) and (min-height: 35rem) {
    :global([data-slot="dialog-content"].queue-dialog) {
      width: 84vw;
      height: 82dvh;
      border-radius: var(--radius-xl);
    }
  }
  @media (max-height: 34rem) {
    .now { padding: .4rem 1rem; gap: .15rem; }
    .now-head :global(.player-volume-slider) { display: none; }
    .feature { flex-direction: row; text-align: start; }
    .feature .labels { flex: 1; }
    .cover { width: 24%; }
    h2 { font-size: 1rem; }
  }
</style>
