<script lang="ts">
  import { Button } from "@prismedia/ui-svelte";
  import { Loader, Pause, Play, RotateCcw, RotateCw } from "@lucide/svelte";

  interface Props {
    buffering?: boolean;
    playing?: boolean;
    onSeek: (delta: number) => void;
    onTogglePlay: () => void;
  }

  let {
    buffering = false,
    playing = false,
    onSeek,
    onTogglePlay,
  }: Props = $props();

  const skipLabelClass = "absolute mt-px text-[0.48rem] font-semibold";
</script>

<div class="flex items-center gap-1">
  <Button variant="ghost" size="icon-lg"
    type="button"
    onclick={() => onSeek(-10)}
    title="Skip back 10s"
    aria-label="Skip back 10s"
  >
    <RotateCcw class="h-4 w-4" />
    <span class={skipLabelClass}>10</span>
  </Button>
  <Button variant="default" size="icon-lg"
    type="button"
    onclick={onTogglePlay}
    class="rounded-full"
    aria-label={playing ? "Pause" : "Play"}
  >
    {#if buffering}
      <Loader
        class="h-4 w-4 animate-spin"
        role="status"
        aria-label="Loading video"
      />
    {:else if playing}
      <Pause class="h-4 w-4" fill="currentColor" />
    {:else}
      <Play class="ml-0.5 size-4" fill="currentColor" />
    {/if}
  </Button>
  <Button variant="ghost" size="icon-lg"
    type="button"
    onclick={() => onSeek(10)}
    title="Skip forward 10s"
    aria-label="Skip forward 10s"
  >
    <RotateCw class="h-4 w-4" />
    <span class={skipLabelClass}>10</span>
  </Button>
</div>
