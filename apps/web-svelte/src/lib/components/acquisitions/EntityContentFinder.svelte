<script lang="ts">
  import CheckNow from "../assistant/CheckNow.svelte";
  import { checkContentFinder } from "$lib/api/generated/prismedia";
  import { onMount } from "svelte";
  import { Button, Card } from "@prismedia/ui-svelte";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { getContentScope, setContentScope } from "$lib/api/generated/prismedia";
  import type { ContentScopeView } from "$lib/api/generated/model";
  import { unwrapGenerated } from "$lib/api/generated-response";

  let { id, kind, monitored }: { id: string; kind: string; monitored: boolean } = $props();
  let scope = $state.raw<ContentScopeView | null>(null);
  let busy = $state(false);
  let error = $state("");
  let receipt = $state("");
  const count = $derived(Number(scope?.retryable ?? 0));
  const music = $derived(kind === ENTITY_KIND.musicArtist || kind === ENTITY_KIND.audioLibrary || kind === ENTITY_KIND.audioTrack);
  const guidance = $derived(music
    ? "Search for individual songs by artist, album and title, including on Soulseek when connected."
    : kind === ENTITY_KIND.videoSeries || kind === ENTITY_KIND.videoSeason || kind === ENTITY_KIND.videoEpisode
      ? "Try alternate titles and numbering for missing episodes. Check season gaps and unusual runtimes."
      : kind === ENTITY_KIND.book
        ? "Try alternate titles and author names. Check audiobook chapters for obsolete entries."
        : "Try alternate titles and numbering when the first search finds no match.");

  async function refresh(enabled?: boolean | null) {
    if (busy) return;
    busy = true;
    error = "";
    receipt = "";
    try {
      if (enabled !== undefined) {
        unwrapGenerated(await setContentScope(id, { enabled }), "Couldn’t save preference.", [204]);
        receipt = enabled && count > 0 ? "Eligible monitors will retry on the next sweep." : "Preference saved.";
      }
      const result = await getContentScope(id);
      scope = result.status === 404 ? null : unwrapGenerated<ContentScopeView>(result, "Couldn’t load preference.");
    } catch {
      error = "Couldn’t refresh AI content finding.";
    } finally {
      busy = false;
    }
  }
  async function checkNow() {
    const count = Number(unwrapGenerated<number | string>(await checkContentFinder({ entityId: id }), "Couldn’t queue the check."));
    return count > 0 ? `Prioritized ${count} ${count === 1 ? "monitor" : "monitors"} for the next sweep.`
      : "No additional searches due. Local checks will run on the next sweep.";
  }

  onMount(() => { void refresh(); });
</script>

{#if scope || error}
  <Card.Root size="sm">
    <Card.Header>
      <Card.Title role="heading" aria-level={2}>AI content finding</Card.Title>
      {#if scope?.globalEnabled}
        <Card.Description>
          {scope.enabled ? "On" : "Off"} · {scope.localEnabled == null ? "Inherited" : "Set here"}
          {#if count} · {count} ready to retry{/if}
        </Card.Description>
      {/if}
    </Card.Header>
    <Card.Content class="flex flex-col gap-2 text-sm text-text-secondary">
      {#if scope?.globalEnabled}
        <p>{guidance}</p>
        {#if scope.finding}<p class="text-text-primary">{scope.finding}</p>{/if}
        {#if !monitored && !count}
          <p>Turn on monitoring for the items you want to find.</p>
        {/if}
        <p class="text-xs">Applies to active monitors here and below. More specific choices take priority. Downloads follow your profile.</p>
        <div class="flex flex-wrap gap-2">
          {#if scope.enabled}
            <CheckNow schedule={checkNow} disabled={busy} failure="Couldn’t queue a check. Refresh the monitoring settings and try again." />
          {:else}
            <Button size="sm" variant="secondary" disabled={busy} onclick={() => refresh(true)}>
              {count ? "Enable and retry" : "Enable here"}
            </Button>
          {/if}
          {#if scope.enabled}
            <Button size="sm" variant="secondary" disabled={busy} onclick={() => refresh(false)}>Pause AI here</Button>
          {/if}
          {#if scope.localEnabled != null}
            <Button size="sm" variant="ghost" disabled={busy} onclick={() => refresh(null)}>Use inherited setting</Button>
          {/if}
        </div>
        {#if count > 50}<p class="text-xs">The next sweep prioritizes up to 50 items. The rest keep their normal schedule.</p>{/if}
      {:else if scope}
        <p>Enable Find missing content in <a href="/settings/assistant#content-finder" class="underline">Assistant settings</a> to use AI with your monitors.</p>
      {/if}
      {#if error}
        <p role="alert">{error} <Button size="sm" variant="ghost" disabled={busy} onclick={() => refresh()}>Retry</Button></p>
      {:else if receipt}
        <p role="status" class="text-xs">{receipt}</p>
      {/if}
    </Card.Content>
  </Card.Root>
{/if}
