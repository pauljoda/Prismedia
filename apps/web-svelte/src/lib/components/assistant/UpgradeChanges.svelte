<script lang="ts">
  import { Check, CircleAlert, Minus, RotateCcw } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import { ENTITY_KIND, resolveEntityHref } from "$lib/entities/entity-codes";
  import type { EpisodeUpgradeView } from "$lib/api/generated/model";
  import { ACQUISITION_STATUS } from "$lib/api/generated/codes";
  import { restoreEpisodeUpgrade } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import EpisodeEvidence from "./EpisodeEvidence.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";

  import { monitorArtwork } from "./monitor-artwork.svelte";
  import MonitorThumbnail from "./MonitorThumbnail.svelte";

  let { seriesId, changes, onrestore, allowComparison = true }: {
    seriesId: string;
    changes: EpisodeUpgradeView[];
    allowComparison?: boolean;
    onrestore?: () => Promise<void>;
  } = $props();
  const artwork = monitorArtwork(() => changes.map(change => change.episodeId));
  const nsfw = useNsfw();
  let restore = $state<EpisodeUpgradeView | null>(null);
  const time = (date: string) => new Date(date).toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });
  const timestamp = (seconds: number) => Math.floor(seconds / 60) + ":" + String(Math.floor(seconds % 60)).padStart(2, "0");
  async function revert() {
    if (!restore || !onrestore) return;
    unwrapGenerated(await restoreEpisodeUpgrade(seriesId, restore.id, { showNsfw: nsfw.mode !== "off" }),
      "Couldn’t verify both copies and exclusive ownership. Check Downloads and the current source.", [204]);
    restore = null;
    await onrestore();
  }
</script>

{#each changes as item (item.id)}
  <article class="min-w-0 border-t border-border-subtle py-3 text-sm">
    <div class="flex flex-wrap items-center gap-3">
      <MonitorThumbnail card={artwork(item.episodeId)} />
      <div class="min-w-0 flex-1">
        <a class="font-medium text-text-primary hover:underline" href={resolveEntityHref(ENTITY_KIND.videoEpisode, item.episodeId)}>{item.title}</a>
        <p class="mt-1 break-all text-xs text-text-secondary">{item.previousQuality ? item.previousQuality + " → " : ""}{item.release}</p>
        <p class="mt-1 text-xs text-text-muted">
          {item.restoredAt ? "Restored " + time(item.restoredAt) : item.restoreUntil ? "Installed · Restore by " + time(item.restoreUntil)
            : item.installedAt ? "Recovery expired" : item.status === ACQUISITION_STATUS.manualImportRequired ? "Held in Downloads"
            : item.status?.replaceAll("-", " ") ?? "Awaiting transfer"}
        </p>
      </div>
      {#if item.restoreUntil && onrestore}
        <Button size="sm" variant="secondary" onclick={() => restore = item}><RotateCcw class="size-4" /> Restore</Button>
      {/if}
    </div>
    {#if allowComparison && item.canCompare}
      {#key item.restoredAt}
        <EpisodeEvidence {seriesId} changeId={item.id} installed={!!item.installedAt} />
      {/key}
    {/if}
    {#if item.review}
      <details class="mt-3 rounded-md bg-surface-2 px-3 py-2">
        <summary class="cursor-pointer text-xs font-medium text-text-primary">{item.review.summary}</summary>
        <dl class="mt-2 divide-y divide-border-subtle text-xs">
          {#each item.review.checks as check}
            <div class="flex flex-wrap items-baseline gap-x-3 gap-y-1 py-2">
              <dt class="flex w-36 items-center gap-1.5 text-text-secondary">
                {#if check.passed == null}<Minus class="size-3.5" /><span class="sr-only">Information</span>
                {:else if check.passed}<Check class="size-3.5" /><span class="sr-only">Passed</span>
                {:else}<CircleAlert class="size-3.5" /><span class="sr-only">Review</span>{/if}
                {check.label}
                {#if check.seconds != null}<span class="tabular-nums text-text-muted">{timestamp(Number(check.seconds))}</span>{/if}
              </dt>
              <dd class="min-w-36 flex-1 text-text-primary">{check.detail}</dd>
            </div>
          {/each}
        </dl>
      </details>
    {/if}
  </article>
{:else}
  <p class="py-4 text-sm text-text-muted">No replacements yet.</p>
{/each}
{#if restore && onrestore}
  <ConfirmDialog open title={"Restore " + restore.title + "?"} message="Replace the current file with the verified original. This episode will be excluded from automatic upgrades."
    confirmLabel="Restore original" onConfirm={revert} onClose={() => restore = null} />
{/if}
