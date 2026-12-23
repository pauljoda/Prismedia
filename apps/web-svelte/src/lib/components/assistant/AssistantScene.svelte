<script lang="ts">
  import { onDestroy } from "svelte";
  import { Button } from "@prismedia/ui-svelte";
  import { previewAssistantScene, inspectAssistantScene } from "$lib/api/generated/prismedia";
  import type { AssistantSceneConsent, MetadataFrame } from "$lib/api/generated/model";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { clock } from "$lib/assistant/assistant-messages";

  let { id, seconds, play }: { id: string; seconds: number | null; play: (at: number) => void } = $props();
  const nsfw = useNsfw();
  let consent = $state.raw<AssistantSceneConsent | null>(null);
  let frames = $state.raw<MetadataFrame[]>([]);
  let pending = $state.raw<AbortController | null>(null);
  let issue = $state("");
  function reset() {
    pending?.abort();
    pending = null;
    consent = null;
    frames = [];
    issue = "";
  }
  onDestroy(reset);

  async function check(approved?: AssistantSceneConsent) {
    if (pending) return;
    const request = new AbortController();
    pending = request;
    issue = "";
    const showNsfw = nsfw.mode !== "off";
    try {
      if (approved) {
        const result = unwrapGenerated<MetadataFrame[]>(await inspectAssistantScene(id, { consent: approved, seconds, showNsfw },
          { signal: request.signal }), "No observations");
        if (request.signal.aborted) return;
        frames = result;
        if (!frames.length) issue = "Vision couldn’t confirm any visible details.";
      } else {
        const result = unwrapGenerated<AssistantSceneConsent>(await previewAssistantScene(id, { showNsfw },
          { signal: request.signal }), "Unavailable");
        if (!request.signal.aborted) consent = result;
      }
    } catch {
      if (request.signal.aborted) return;
      consent = null;
      issue = approved ? "Couldn’t check this scene. Check the source, Vision connection and usage limits."
        : "Requires one local video source and a Vision model with metadata and video frame access.";
    } finally {
      if (pending === request) pending = null;
    }
  }
</script>

<div class="mt-2 text-sm text-text-secondary">
  {#if pending}
    <span role="status">{consent ? "Checking frames…" : "Checking availability…"}</span>
    <Button size="xs" variant="ghost" onclick={reset}>Cancel</Button>
  {:else if issue}
    <p role="status">{issue} <Button size="xs" variant="ghost" onclick={reset}>Dismiss</Button></p>
  {:else if consent && frames.length}
    <p class="mb-1 text-mono-sm text-text-muted">{consent.providerName} · {consent.model} · sampled frames</p>
    {#each frames as frame (frame.seconds)}
      <div class="flex items-baseline gap-1">
        <Button size="xs" variant="ghost" class="tabular-nums" onclick={() => play(Number(frame.seconds))}>{clock(frame.seconds)}</Button>
        <span>{frame.uncertain ? "Uncertain · " : ""}{[frame.title, ...frame.details].filter(Boolean).join(" · ") || "No distinct details"}</span>
      </div>
    {/each}
  {:else if consent}
    <p>Send up to three frames {seconds === null ? "from across this video" : `around ${clock(seconds)}`} to
      <strong>{consent.providerName} · {consent.model}</strong>? {consent.usesPlan ? "Uses plan allowance." : "Usage charges may apply."}</p>
    <div class="mt-2 flex gap-1">
      <Button size="sm" onclick={() => check(consent!)}>Send frames</Button>
      <Button size="sm" variant="ghost" onclick={reset}>Cancel</Button>
    </div>
  {:else}
    <Button size="xs" variant="ghost" onclick={() => check()}>{seconds === null ? "Inspect sample frames" : "Inspect scene"}</Button>
  {/if}
</div>
