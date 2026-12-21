<script lang="ts">
  import CheckNow from "../assistant/CheckNow.svelte";
  import { checkContentFinder } from "$lib/api/generated/prismedia";
  import { onMount } from "svelte";
  import { Button, Toggle } from "@prismedia/ui-svelte";
  import { configureContentFinder, getContentFinder, restoreContentTrack } from "$lib/api/generated/prismedia";
  import type { ContentFinderView } from "$lib/api/generated/model";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { useSession } from "$lib/stores/session.svelte";
  import { ENTITY_KIND, resolveEntityHref } from "$lib/entities/entity-codes";
  import SettingsRow from "../settings/SettingsRow.svelte";

  const session = useSession();
  let view = $state.raw<ContentFinderView | null>(null);
  let busy = $state(false);
  let error = $state("");
  let expanded = $state(false);
  const ready = $derived(session.ai?.upgradeReady ?? view?.ready ?? false);

  async function update(enabled?: boolean, restoreId?: string) {
    if (busy) return;
    busy = true;
    error = "";
    try {
      if (restoreId) {
        unwrapGenerated(await restoreContentTrack(restoreId), "Couldn’t restore entry.", [204]);
      }
      if (enabled !== undefined) {
        unwrapGenerated(await configureContentFinder({ enabled }), "Couldn’t change content finding.", [204]);
      }
      view = unwrapGenerated<ContentFinderView>(await getContentFinder(), "Couldn’t read content finding.");
    } catch {
      error = restoreId ? "Couldn’t confirm the restore. Refresh activity to check the entry." : "Couldn’t refresh content finding. Check your Background model and try again.";
    } finally {
      busy = false;
    }
  }
  async function checkNow() {
    const count = Number(unwrapGenerated<number | string>(await checkContentFinder(), "Couldn’t queue the check."));
    return count > 0 ? `Prioritized ${count} ${count === 1 ? "monitor" : "monitors"} for the next sweep.`
      : "No additional searches due. Local checks will run on the next sweep.";
  }

  onMount(() => { void update(); });
</script>

<SettingsRow label="Find missing content" for="content-finder" descriptionId="content-finder-help">
  {#snippet description()}
    When a monitored item still has no match, try another search using its title, aliases or numbering.
    After three checks for one series today, other waiting titles get priority. Repeated misses wait up to a week.
    Use the AI Management tab on an item to change this setting for it and its children.
    <span class="mt-1 block">Daily local checks flag season gaps, unusual runtimes and missing songs. If a missing audiobook entry has verified replacement chapters, it can be hidden. Undo it in Recent activity. Files stay in place.</span>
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
    {#if view && (view.enabled || view.recent.length || view.inspections.length)}
      <div class="flex flex-wrap items-center gap-2 text-xs text-text-secondary">
        <span>{view.callsToday} of {view.dailyLimit} checks today · At most once per item every 24 hours</span>
        {#if view.enabled && ready}
          <CheckNow schedule={checkNow} disabled={busy} failure="Couldn’t queue a check. Check your background model and monitoring permissions." />
        {/if}
        <Button variant="secondary" size="sm" aria-expanded={expanded} onclick={() => { expanded = !expanded; if (expanded) void update(); }}>
          {expanded ? "Hide activity" : "Recent activity"}
        </Button>
      </div>
      {#if expanded}
        {#if view.inspections.length}
          <h3 class="mt-3 text-sm font-medium">Local checks</h3>
          <ul class="max-h-80 overflow-y-auto divide-y divide-border-subtle text-sm">
            {#each view.inspections as item (item.entityId)}
              {@const href = resolveEntityHref(item.kind, item.entityId, item.parentId && item.kind === ENTITY_KIND.videoSeason
                ? { id: item.parentId, kind: ENTITY_KIND.videoSeries } : undefined)}
              <li class="flex flex-wrap items-center justify-between gap-2 py-2">
                <div class="min-w-0 flex-1 basis-48 break-words">
                  {#if href}<a {href} class="font-medium hover:underline">{item.title}</a>{:else}{item.title}{/if}
                  <p class="text-text-secondary">{item.result}</p>
                  <time class="text-xs text-text-secondary" datetime={item.at}>{new Date(item.at).toLocaleString()}</time>
                </div>
                {#if item.canRestore}
                  <Button variant="secondary" size="sm" disabled={busy} onclick={() => update(undefined, item.entityId)}>Restore entry</Button>
                {/if}
              </li>
            {/each}
          </ul>
        {/if}
        <h3 class="mt-3 text-sm font-medium">Assisted searches</h3>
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
