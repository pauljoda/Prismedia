<!--
  An episode the series' metadata provider lists but the library does not have. It can be
  requested, never played. A wanted placeholder requests directly; otherwise the season opens
  in the existing request review.
-->
<script lang="ts">
  import { Download } from "@lucide/svelte";
  import { Button, buttonVariants } from "@prismedia/ui-svelte";
  import type { ProviderEpisodeCandidate } from "$lib/api/generated/model";
  import { getGetPluginIconUrl } from "$lib/api/generated/prismedia";
  import { requestReviewHref } from "$lib/assistant/assistant-providers";
  import PluginIcon from "$lib/components/plugins/PluginIcon.svelte";
  import { commitEntityRequest } from "$lib/api/requests";
  import { episodeCode } from "$lib/entities/episode-playback";
  import { useSession } from "$lib/stores/session.svelte";

  interface Props {
    candidate: ProviderEpisodeCandidate;
    rank: number;
    /** Called after navigation starts, so a full-screen chat can step aside. */
    onnavigate?: () => void;
  }

  let { candidate, rank, onnavigate }: Props = $props();

  const session = useSession();
  const code = $derived(episodeCode(Number(candidate.seasonNumber), Number(candidate.episodeNumber)));
  const reviewHref = $derived(requestReviewHref(candidate.request));

  let requestState = $state<"idle" | "sending" | "sent">("idle");
  let requestError = $state<string | null>(null);

  async function request(entityId: string) {
    requestState = "sending";
    requestError = null;
    try {
      await commitEntityRequest(entityId);
      requestState = "sent";
    } catch (error) {
      requestState = "idle";
      requestError = error instanceof Error ? error.message : "Could not request this episode.";
    }
  }
</script>

<article class="rounded-md border border-dashed border-border-subtle bg-surface-1 p-3" aria-label={`Missing episode ${rank}: ${candidate.title}`}>
  <div class="flex items-start gap-3">
    <span class="tabular-nums text-mono-sm text-text-disabled">{rank}</span>
    <div class="min-w-0 flex-1">
      <p class="truncate text-mono-sm text-text-muted">
        {candidate.seriesTitle}{#if code}<span class="text-text-disabled"> · </span>{code}{/if}
      </p>
      <p class="line-clamp-2 font-heading text-sm font-semibold text-text-primary">{candidate.title}</p>
      {#if candidate.overview}
        <p class="mt-1.5 line-clamp-3 text-sm text-text-secondary">{candidate.overview}</p>
      {/if}
    </div>
  </div>

  <div class="mt-2.5 flex flex-wrap items-center gap-2">
    <PluginIcon name={candidate.request.pluginId} iconUrl={getGetPluginIconUrl(candidate.request.pluginId)} class="size-6" />
    <span class="text-mono-sm text-text-muted">Not in your library{#if candidate.airDate}<span class="text-text-disabled"> · </span>{candidate.airDate}{/if}</span>
    {#if session.canRequestContent}
      <span class="ml-auto"></span>
      {#if requestState === "sent"}
        <span class="text-mono-sm text-text-secondary" role="status">Requested</span>
      {:else if candidate.localEntityId}
        <Button size="sm" variant="secondary" disabled={requestState === "sending"} onclick={() => request(candidate.localEntityId!)}>
          <Download class="size-3.5" aria-hidden="true" />Request
        </Button>
      {:else}
        <a href={reviewHref} class={buttonVariants({ size: "sm", variant: "secondary" })} onclick={() => onnavigate?.()}>
          <Download class="size-3.5" aria-hidden="true" />Request season
        </a>
      {/if}
    {/if}
  </div>
  {#if requestError}
    <p class="mt-1.5 text-sm text-error-text" role="alert">{requestError}</p>
  {/if}
</article>
