<script lang="ts">
  import { onMount } from "svelte";
  import { Button, Slider, findFrameAtTime, loadTrickplayFrames, type TrickplayFrame } from "@prismedia/ui-svelte";
  import { Play, RefreshCw } from "@lucide/svelte";
  import { getGetVisualFilterFrameUrl } from "$lib/api/generated/prismedia";
  import { apiPath } from "$lib/api/orval-fetch";
  import { formatTime } from "./video-player-format";
  import FilmStrip from "./FilmStrip.svelte";

  let { entityId, duration, playlist, pictureFilter, hideNsfw, time = $bindable(), starting, onPlay }: {
    entityId: string; duration: number; playlist: string; pictureFilter: string; hideNsfw: boolean;
    time: number; starting: boolean; onPlay: () => void;
  } = $props();

  const end = $derived(Math.max(0, Math.ceil(duration) - 1));
  let drag = $state<number | null>(null);
  let frames = $state.raw<TrickplayFrame[]>([]);
  let canvas: HTMLCanvasElement;
  let retry = $state(0);
  let failed = $state(false);
  let sharp = $state(false);
  let drawnAt = $state<number>();
  let drawnTile = $state.raw<TrickplayFrame>();
  const position = $derived(Math.min(end, Math.max(0, Math.round(drag ?? time))));
  const frameUrl = $derived(apiPath(getGetVisualFilterFrameUrl(entityId, { seconds: position, hideNsfw })));
  const tile = $derived(frames[findFrameAtTime(frames, position)]);

  onMount(() => {
    if (playlist) void loadTrickplayFrames(playlist).then(result => frames = result).catch(() => {});
  });

  // Crop only the selected cell. Filtering the full sprite would magnify GPU work on each adjustment.
  $effect(() => {
    const frame = tile;
    if (!frame || sharp) return;
    const image = new Image();
    image.onload = () => {
      canvas.width = frame.width;
      canvas.height = frame.height;
      canvas.getContext("2d")!.drawImage(image, frame.x, frame.y, frame.width, frame.height, 0, 0, frame.width, frame.height);
      drawnAt = frame.start;
      drawnTile = frame;
    };
    image.src = frame.url;
    return () => { image.onload = null; };
  });

  // Cancel stale decodes immediately. Adjustments only touch the CSS filter, never the request.
  $effect(() => {
    const seconds = position;
    const url = frameUrl;
    retry;
    sharp = false;
    failed = false;
    if (drag !== null) return;
    const controller = new AbortController();
    const signal = controller.signal;
    const timer = setTimeout(async () => {
      let objectUrl: string | undefined;
      try {
        const response = await fetch(url, { signal });
        if (!response.ok) throw new Error();
        objectUrl = URL.createObjectURL(await response.blob());
        const image = new Image();
        image.src = objectUrl;
        await image.decode();
        if (signal.aborted) return;
        canvas.width = image.naturalWidth;
        canvas.height = image.naturalHeight;
        canvas.getContext("2d")!.drawImage(image, 0, 0);
        drawnAt = seconds;
        drawnTile = undefined;
        sharp = true;
      } catch {
        if (!signal.aborted) failed = true;
      } finally {
        if (objectUrl) URL.revokeObjectURL(objectUrl);
      }
    }, 220);
    return () => { clearTimeout(timer); controller.abort(); };
  });
</script>

<div class="absolute inset-0 grid grid-rows-[minmax(0,1fr)_auto_auto]">
  <div class="relative min-h-0">
    <canvas bind:this={canvas} class="absolute inset-0 size-full object-contain" style:filter={pictureFilter}
      aria-label={drawnAt == null ? "Picture preview" : "Picture preview at " + formatTime(drawnAt)}></canvas>
    {#if drawnAt == null && !failed}
      <p role="status" class="absolute inset-0 grid place-items-center text-text-secondary">Loading frame…</p>
    {/if}
    {#if !sharp && drawnAt != null}
      <span class="absolute start-2 top-2 rounded-xs bg-surface-1 px-2 py-1 text-xs text-text-primary">
        {tile && drawnTile === tile ? "Quick preview" : "Last frame"}
      </span>
    {/if}
    {#if failed}
      <Button variant="secondary" size="sm" class="absolute end-2 top-2" onclick={() => retry++}>
        <RefreshCw /> Retry frame
      </Button>
    {/if}
  </div>
  <div class="flex items-center gap-3 px-3 py-1">
    <Button variant="ghost" size="icon" aria-label="Play from here" title="Play from here" disabled={starting}
      onclick={onPlay}><Play /></Button>
    <span class="text-mono-tabular text-xs whitespace-nowrap">{formatTime(position)} / {formatTime(duration)}</span>
    <Slider type="single" thumbLabel="Preview position" min={0} max={end} step={1} value={position}
      onValueChange={seconds => time = seconds} class="min-w-0 flex-1" />
  </div>
  {#if frames.length}
    <div class="strip min-w-0">
      <FilmStrip playlistUrl={playlist} {duration} currentTime={time} videoEl={null}
        onPreview={value => drag = value} onSeek={value => time = Math.min(value, end)} />
    </div>
  {/if}
</div>

<style>
  @container (height < 17rem) {
    .strip { display: none; }
  }
</style>
