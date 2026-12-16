<script lang="ts">
  import { ListEnd, ListStart } from "@lucide/svelte";
  import { DropdownMenu } from "@prismedia/ui-svelte";
  import { useAudioPlayback } from "$lib/stores/audio-playback.svelte";

  let { onQueue }: { onQueue: (next: boolean) => void } = $props();
  const playback = useAudioPlayback();
</script>

{#if playback?.canEditQueue}
  {#if playback.currentTrack}
    <DropdownMenu.Item onSelect={() => onQueue(true)}><ListStart />Play next</DropdownMenu.Item>
  {/if}
  <DropdownMenu.Item onSelect={() => onQueue(false)}><ListEnd />Add to queue</DropdownMenu.Item>
{/if}
