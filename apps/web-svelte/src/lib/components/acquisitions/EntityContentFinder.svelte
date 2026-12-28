<script lang="ts">
  import CheckNow from "../assistant/CheckNow.svelte";
  import SettingsRow from "../settings/SettingsRow.svelte";
  import { onMount } from "svelte";
  import { Sparkles } from "@lucide/svelte";
  import { Alert, Button, Card, Select, buttonVariants } from "@prismedia/ui-svelte";
  import StatePlaceholder from "../StatePlaceholder.svelte";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { checkContentFinder, getContentScope, setContentScope } from "$lib/api/generated/prismedia";
  import type { ContentScopeView } from "$lib/api/generated/model";
  import { unwrapGenerated } from "$lib/api/generated-response";

  let { id, kind, monitored, openAcquisition }: {
    id: string;
    kind: string;
    monitored: boolean;
    openAcquisition: () => void;
  } = $props();
  let scope = $state.raw<ContentScopeView | null>(null);
  let busy = $state(false);
  let error = $state("");
  let receipt = $state("");
  const count = $derived(Number(scope?.retryable ?? 0));
  const guidance = $derived.by(() => {
    switch (kind) {
      case ENTITY_KIND.musicArtist:
        return "Look for missing albums and songs by this artist. Try individual tracks on Soulseek when connected.";
      case ENTITY_KIND.audioLibrary:
        return "Look for missing songs on this album by artist and title, including on Soulseek when connected.";
      case ENTITY_KIND.audioTrack:
        return "Search for this song by artist, album and title, including on Soulseek when connected.";
      case ENTITY_KIND.videoSeries:
      case ENTITY_KIND.videoSeason:
      case ENTITY_KIND.videoEpisode:
        return "Try alternate titles and numbering for missing episodes. Existing files stay in place.";
      case ENTITY_KIND.book:
        return "Try alternate titles and author names. Check audiobook chapters for obsolete entries.";
      default:
        return "Try alternate titles and numbering when the first search finds no match.";
    }
  });
  const choices = $derived([
    { value: null, label: scope?.localEnabled == null ? `Inherited · ${scope?.enabled ? "On" : "Off"}` : "Use inherited setting" },
    { value: true, label: "On here" },
    { value: false, label: "Off here" },
  ]);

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
      scope = null;
      error = "Couldn’t confirm the current setting.";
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

{#if error}
  <Alert.Root variant="destructive">
    <Alert.Title>{error}</Alert.Title>
    <Alert.Description>
      <Button size="sm" variant="secondary" class="mt-2" disabled={busy} onclick={() => refresh()}>Retry</Button>
    </Alert.Description>
  </Alert.Root>
{:else if !scope}
  <StatePlaceholder icon={Sparkles} {busy}
    title={busy ? "Loading AI settings…" : "AI management is unavailable for this item"} />
{:else if !scope.globalEnabled}
  <StatePlaceholder icon={Sparkles} title="Find missing content is off"
    description="Turn it on in Assistant settings to use AI with your monitors.">
    <a href="/settings/assistant#content-finder" class={buttonVariants({ variant: "secondary", size: "sm" })}>Open Assistant settings</a>
  </StatePlaceholder>
{:else}
  <Card.Root size="sm">
    <Card.Content>
      <SettingsRow label="Find missing content" class="py-0">
        {#snippet description()}
          {guidance}
          <span class="mt-1 block">Downloads follow your profile. Only active monitors are included. More specific settings take priority.</span>
        {/snippet}
        <div class="w-48 max-w-full">
          <Select size="sm" ariaLabel="Find missing content" disabled={busy}
            value={String(scope.localEnabled)}
            options={choices.map(({ value, label }) => ({ value: String(value), label }))}
            onchange={next => refresh(choices.find(choice => String(choice.value) === next)?.value)} />
        </div>
        {#snippet detail()}
          <div class="flex flex-wrap items-center gap-2 border-t border-border-subtle pt-3 text-sm text-text-secondary">
            {#if scope?.finding}<p class="basis-full text-text-primary">{scope.finding}</p>{/if}
            {#if scope?.enabled}
              <CheckNow schedule={checkNow} disabled={busy} failure="Couldn’t queue a check. Refresh the monitoring settings and try again." />
            {/if}
            {#if !monitored}
              <Button size="sm" variant="secondary" onclick={openAcquisition}>Manage monitoring</Button>
            {/if}
            {#if count > 0}
              <span>{count} eligible for retry{count > 50 ? " · Up to 50 per check" : ""}</span>
            {:else if !monitored}
              <span>Turn on monitoring in Acquisition for the items you want to find.</span>
            {/if}
            {#if receipt}<p role="status" class="basis-full text-xs">{receipt}</p>{/if}
          </div>
        {/snippet}
      </SettingsRow>
    </Card.Content>
  </Card.Root>
{/if}
