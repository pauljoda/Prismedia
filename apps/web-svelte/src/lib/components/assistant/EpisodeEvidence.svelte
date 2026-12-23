<script lang="ts">
  import { onDestroy, tick } from "svelte";
  import { Button } from "@prismedia/ui-svelte";
  import { compareEpisodeUpgrade } from "$lib/api/generated/prismedia";
  import type { EpisodeEvidence } from "$lib/api/generated/model";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { useNsfw } from "$lib/nsfw/store.svelte";

  let { seriesId, changeId, installed }: { seriesId: string; changeId: string; installed: boolean } = $props();
  const nsfw = useNsfw();
  const label = $derived(installed ? "Upgrade" : "Candidate");
  let evidence = $state.raw<EpisodeEvidence | null>(null);
  let request = $state.raw<AbortController | null>(null);
  let error = $state(false);
  let frame = $state(0);
  let clip = $state(0);
  let enlarged = $state(false);
  let showNew = $state(true);
  let hearNew = $state(false);
  let player = $state<HTMLAudioElement>();
  const picture = $derived(evidence?.frames[frame]);
  const audio = $derived(evidence?.audio[clip]);
  const time = (seconds: number) => Math.floor(seconds / 60) + ":" + String(Math.floor(seconds % 60)).padStart(2, "0");

  function close() {
    request?.abort();
    request = null;
    evidence = null;
    error = false;
    frame = clip = 0;
    enlarged = hearNew = false;
  }
  onDestroy(close);

  async function load() {
    const current = new AbortController();
    error = false;
    request = current;
    try {
      const data = unwrapGenerated<EpisodeEvidence>(await compareEpisodeUpgrade(seriesId, changeId,
        { showNsfw: nsfw.mode !== "off" }, { signal: current.signal }), "Comparison unavailable");
      if (!current.signal.aborted) evidence = data;
    } catch {
      if (!current.signal.aborted) error = true;
    } finally {
      if (request === current) request = null;
    }
  }

  async function switchTrack(next: boolean) {
    if (!audio || !player || hearNew === next) return;
    const element = player;
    const position = element.currentTime;
    const playing = !element.paused;
    hearNew = next;
    await tick();
    if (element !== player) return;
    element.currentTime = position;
    if (playing) void element.play().catch(() => {});
  }
</script>

<div class="mt-3 grid min-w-0 gap-3 text-xs">
  {#if request}
    <div class="flex flex-wrap items-center gap-3">
      <span role="status">Verifying both copies and decoding samples…</span>
      <Button variant="ghost" size="sm" onclick={close}>Cancel</Button>
    </div>
  {:else if !evidence}
    {#if error}<p role="alert">Comparison unavailable. Check that both copies are unchanged and still available, or retry when the decoder is free.</p>{/if}
    <Button size="sm" variant="secondary" class="justify-self-start" onclick={load}>{error ? "Retry comparison" : "Compare picture & sound"}</Button>
  {:else}
    {#if picture}
      <div class="flex flex-wrap items-center gap-1">
        {#each evidence.frames as moment, index}
          <Button size="sm" variant={frame === index ? "secondary" : "ghost"} aria-pressed={frame === index}
            aria-label={"Frame at " + time(Number(moment.seconds))} onclick={() => frame = index}>{time(Number(moment.seconds))}</Button>
        {/each}
        <Button size="sm" variant="ghost" class="ml-auto" onclick={() => enlarged = !enlarged}>{enlarged ? "Side by side" : "Enlarge"}</Button>
      </div>
      {#if enlarged}
        <div class="flex gap-2">
          <Button size="sm" variant={showNew ? "ghost" : "secondary"} aria-pressed={!showNew} onclick={() => showNew = false}>Original</Button>
          <Button size="sm" variant={showNew ? "secondary" : "ghost"} aria-pressed={showNew} onclick={() => showNew = true}>{label}</Button>
        </div>
      {/if}
      <div class="grid gap-2" class:paired={!enlarged}>
        {#each [false, true] as next}
          {#if !enlarged || next === showNew}
            <figure class="min-w-0">
              <img class="w-full rounded-sm bg-surface-3" src={"data:image/jpeg;base64," + (next ? picture.candidate : picture.original)}
                alt={(next ? label : "Original") + " frame at " + time(Number(picture.seconds))} />
              {#if !enlarged}<figcaption class="mt-1 text-text-secondary">{next ? label : "Original"}</figcaption>{/if}
            </figure>
          {/if}
        {/each}
      </div>
      <p class="text-text-secondary">{picture.detail}</p>
    {/if}
    {#if audio}
      <div class="flex flex-wrap items-center gap-1 border-t border-border-subtle pt-3">
        {#each evidence.audio as moment, index}
          <Button size="sm" variant={clip === index ? "secondary" : "ghost"} aria-pressed={clip === index}
            aria-label={"Sound at " + time(Number(moment.seconds))} onclick={() => clip = index}>{time(Number(moment.seconds))}</Button>
        {/each}
      </div>
      <div class="flex flex-wrap items-center gap-2">
        <Button size="sm" variant={hearNew ? "ghost" : "secondary"} aria-pressed={!hearNew} onclick={() => switchTrack(false)}>Original audio</Button>
        <Button size="sm" variant={hearNew ? "secondary" : "ghost"} aria-pressed={hearNew} onclick={() => switchTrack(true)}>{label} audio</Button>
        {#key clip}
          <audio bind:this={player} controls preload="metadata" class="h-9 w-full min-w-0 sm:flex-1"
            aria-label={(hearNew ? label : "Original") + " audio at " + time(Number(audio.seconds))}
            src={"data:audio/wav;base64," + (hearNew ? audio.candidate : audio.original)}></audio>
        {/key}
      </div>
      <p class="text-text-secondary">{audio.detail} · Mono timing samples</p>
    {:else}
      <p class="text-text-secondary">No paired audio available for this review.</p>
    {/if}
    <Button variant="ghost" size="sm" class="justify-self-start" onclick={close}>Close comparison</Button>
  {/if}
</div>

<style>
  .paired { grid-template-columns: repeat(2, minmax(0, 1fr)); }
</style>
