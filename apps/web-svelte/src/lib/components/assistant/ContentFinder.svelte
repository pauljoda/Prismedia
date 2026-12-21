<script lang="ts">
  import { onMount } from "svelte";
  import { Button, Toggle } from "@prismedia/ui-svelte";
  import { configureContentFinder, getContentFinder } from "$lib/api/generated/prismedia";
  import type { ContentFinderView } from "$lib/api/generated/model";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { useSession } from "$lib/stores/session.svelte";
  import SettingsRow from "../settings/SettingsRow.svelte";

  const session = useSession();
  let view = $state.raw<ContentFinderView | null>(null);
  let busy = $state(false);
  let error = $state("");
  let expanded = $state(false);
  const ready = $derived(session.ai?.upgradeReady ?? view?.ready ?? false);

  async function update(enabled?: boolean) {
    if (busy) return;
    busy = true;
    error = "";
    try {
      if (enabled !== undefined) {
        unwrapGenerated(await configureContentFinder({ enabled }), "Couldn’t change content finding.", [204]);
      }
      view = unwrapGenerated<ContentFinderView>(await getContentFinder(), "Couldn’t read content finding.");
    } catch {
      error = "Couldn’t refresh content finding. Check your Background model and try again.";
    } finally {
      busy = false;
    }
  }
  onMount(() => { void update(); });
</script>

<SettingsRow label="Find missing content" for="content-finder" descriptionId="content-finder-help">
  {#snippet description()}
    When a monitored item still has no match, try another search using its title, aliases or numbering.
    After three checks for one series today, other waiting titles get priority. Repeated misses wait up to a week.
    Existing files stay as they are.
    <span class="mt-1 block text-xs">The Background model receives title details and rejection reasons. Matches can download automatically under your profiles, including in shared libraries. Adult content is excluded.</span>
    {#if view && !ready}
      <span class="mt-1 block">{view.enabled ? "Paused." : ""} Choose a Background model with “Titles and descriptions” access.</span>
    {/if}
  {/snippet}
  <Toggle id="content-finder" ariaLabel="Find missing content" ariaDescribedby="content-finder-help"
    checked={view?.enabled ?? false} disabled={!view || busy || (!ready && !view.enabled)}
    onchange={(enabled) => void update(enabled)} />
  {#snippet detail()}
    {#if error}
      <p role="alert" class="text-sm text-error-text">{error} <Button variant="secondary" size="sm" onclick={() => update()}>Retry</Button></p>
    {/if}
    {#if view && (view.enabled || view.recent.length)}
      <div class="flex flex-wrap items-center gap-2 text-xs text-text-secondary">
        <span>{view.callsToday} of {view.dailyLimit} checks today · At most once per item every 24 hours</span>
        <Button variant="secondary" size="sm" aria-expanded={expanded} onclick={() => { expanded = !expanded; if (expanded) void update(); }}>
          {expanded ? "Hide activity" : "Recent activity"}
        </Button>
      </div>
      {#if expanded}
        <ul class="mt-2 divide-y divide-border-subtle text-sm">
          {#each view.recent as item}
            <li class="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 py-2">
              <div class="min-w-0 flex-1 basis-48 break-words">
                <strong class="font-medium">{item.title}</strong>
                {#if item.query}<p class="text-xs text-text-secondary">Searched for “{item.query}”</p>{/if}
              </div>
              <div>{item.result} <time class="ml-1 text-xs text-text-secondary" datetime={item.at}>{new Date(item.at).toLocaleString()}</time></div>
            </li>
          {:else}
            <li class="py-2 text-text-secondary">No assisted searches yet. Active monitors retry on their normal schedule.</li>
          {/each}
        </ul>
      {/if}
    {/if}
  {/snippet}
</SettingsRow>
