<script lang="ts">
  import { Button, buttonVariants } from "@prismedia/ui-svelte";
  import { Check, ListMusic, Loader2 } from "@lucide/svelte";
  import { resolve } from "$app/paths";
  import { PLAYLIST_SAVED_EVENT, PlaylistSave } from "$lib/collections/playlists";
  import { clearEntityIndexPageCache } from "../entities/entity-index-page.svelte";
  import type { AudioTrackListItemDto } from "$lib/entities/media-view-models";
  import { resolveAudioArtwork, resolveAudioArtist, type PlaybackContext } from "$lib/stores/audio-playback.svelte";
  import { formatDuration } from "$lib/utils/format";
  import TextField from "../forms/TextField.svelte";

  let { tracks, context, onBack, onClose }: {
    tracks: AudioTrackListItemDto[];
    context: PlaybackContext | null;
    onBack: () => void;
    onClose: () => void;
  } = $props();
  const ids = $derived(tracks.map(track => track.id));
  const firstTracks = $derived.by(() => {
    const unique = new Map<string, AudioTrackListItemDto>();
    for (const track of tracks) if (!unique.has(track.id)) unique.set(track.id, track);
    return Array.from(unique.values());
  });
  const attempt = new PlaylistSave();
  let title = $state("");
  let busy = $state(false);
  let error = $state("");
  let created = $state(false);
  let saved = $state<{ id: string; title: string }>();

  async function save(event: SubmitEvent) {
    event.preventDefault();
    if (busy || !title.trim()) return;
    busy = true;
    error = "";
    try {
      saved = await attempt.save(title, ids);
      clearEntityIndexPageCache();
      window.dispatchEvent(new Event(PLAYLIST_SAVED_EVENT));
    } catch {
      created = attempt.title !== undefined;
      error = created
        ? "Playlist created. Retry to finish adding tracks to it."
        : "Couldn’t create the playlist. Try again.";
    } finally {
      busy = false;
    }
  }
</script>

<div class="grid content-start gap-4 overflow-y-auto p-4 sm:p-6">
  <h3 class="flex items-center gap-2 font-heading text-lg font-semibold">
    {#if saved}<Check class="size-5" />Playlist saved{:else}<ListMusic class="size-5" />Save as playlist{/if}
  </h3>
  {#if saved}
    <p role="status" class="text-sm text-text-secondary [overflow-wrap:anywhere]">{saved.title} · {firstTracks.length} {firstTracks.length === 1 ? "track" : "tracks"}</p>
    <div class="flex flex-wrap justify-end gap-2">
      <Button variant="ghost" onclick={onBack}>Back to queue</Button>
      <a href={resolve("/collections/[id]", { id: saved.id })} onclick={onClose} class={buttonVariants({ variant: "outline" })}>Open playlist</a>
    </div>
  {:else}
    <form class="grid gap-4" onsubmit={save}>
      <p class="text-sm text-text-secondary">
        Current track and Up Next · {firstTracks.length} {firstTracks.length === 1 ? "track" : "tracks"} in playback order.
        {#if tracks.length !== firstTracks.length}Repeated tracks are saved once, at their first position.{/if}
      </p>
      <TextField label="Playlist name" value={title} onChange={value => title = value} disabled={busy || created} autocomplete="off" />
      {#if error}<p role="alert" class="text-sm text-error-text">{error}</p>{/if}
      <div class="flex flex-wrap justify-end gap-2">
        <Button type="button" variant="ghost" disabled={busy} onclick={onBack}>Cancel</Button>
        <Button type="submit" variant="primary" disabled={!title.trim() || busy}>
          {#if busy}<Loader2 class="animate-spin" />{/if}
          {created ? "Retry" : "Save playlist"}
        </Button>
      </div>
    </form>
  {/if}
  <ol class="divide-y divide-border-subtle" aria-label="Playlist order">
    {#each firstTracks as track, index (track.id)}
      <li class="flex items-center gap-3 py-2.5">
        <span class="min-w-5 text-right font-mono text-xs text-text-muted">{index + 1}</span>
        <img loading="lazy" class="size-10 rounded-xs object-cover" alt="" src={resolveAudioArtwork(track, context)} />
        <div class="min-w-0 flex-1 [overflow-wrap:anywhere]">
          <p class="text-sm font-medium">{track.title}</p>
          <p class="text-xs text-text-muted">{resolveAudioArtist(track, context).name ?? ""}</p>
        </div>
        <span class="font-mono text-xs tabular-nums text-text-muted">{formatDuration(track.duration) ?? ""}</span>
      </li>
    {/each}
  </ol>
</div>
