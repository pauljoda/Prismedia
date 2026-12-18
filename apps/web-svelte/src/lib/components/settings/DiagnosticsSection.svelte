<script lang="ts">
  import { ArrowUpRight, Fingerprint, GalleryThumbnails } from "@lucide/svelte";
  import { Button, Panel, buttonVariants } from "@prismedia/ui-svelte";
  import { rebuildPreviews, backfillFingerprints } from "$lib/api/jobs";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import ServerHealth from "./ServerHealth.svelte";

  const actions = [
    {
      title: "Media previews",
      label: "Rebuild previews",
      icon: GalleryThumbnails,
      description: "Regenerate previews for all supported media across every library.",
      confirmation: "This queues new previews even where previews already exist. Processing a large library can take hours and slow down playback.",
      run: rebuildPreviews,
    },
    {
      title: "Missing fingerprints",
      label: "Backfill fingerprints",
      icon: Fingerprint,
      description: "Generate missing fingerprints for matching and duplicate detection.",
      confirmation: "This checks every library for missing fingerprints. Only enabled algorithms run. MD5 reads each file in full.",
      run: backfillFingerprints,
    },
  ];

  let health: ServerHealth;
  let ready = $state(false);
  let selected = $state<(typeof actions)[number] | null>(null);
  let outcome = $state("");
  let warnings = $state<string[]>([]);
  async function enqueue() {
    if (!selected) return;
    await health.refreshIfStale();
    if (!ready) throw new Error(warnings.join(" ") || "Check server health before queuing work.");
    const { enqueued, skipped } = await selected.run();
    outcome = [selected.title, enqueued.toLocaleString() + " queued", skipped.toLocaleString() + " skipped"].join(" · ");
  }
</script>

<div class="grid items-start gap-4 [grid-template-columns:repeat(auto-fit,minmax(min(100%,27rem),1fr))]">
<ServerHealth bind:this={health} onReadiness={(allowed, next) => { ready = allowed; warnings = next; }} />
<Panel>
  <div class="flex min-h-16 flex-wrap items-center justify-between gap-2 border-b border-border-subtle px-4 py-3">
    <h2 class="font-heading text-base font-semibold">Maintenance</h2>
    <a href="/jobs" class={buttonVariants({ variant: "ghost", size: "sm" })}>View jobs <ArrowUpRight /></a>
  </div>
  {#each warnings as warning}
    <p class="px-4 pt-3 text-sm text-warning-text">{warning}</p>
  {/each}
  <div class="divide-y divide-border-subtle">
    {#each actions as action}
      {@const Icon = action.icon}
      <div class="flex flex-wrap items-center justify-between gap-3 p-4">
        <div class="flex min-w-0 flex-1 basis-72 items-start gap-3">
          <Icon class="mt-0.5 size-4 shrink-0 text-text-muted" />
          <div>
            <h3 class="text-sm font-medium">{action.title}</h3>
            <p class="mt-1 text-xs leading-relaxed text-text-muted">{action.description}</p>
          </div>
        </div>
        <Button variant="secondary" size="sm" class="ml-auto" disabled={!ready} onclick={() => { selected = action; outcome = ""; }}>
          {action.label}
        </Button>
      </div>
    {/each}
  </div>
  {#if outcome}
    <p role="status" class="border-t border-border-subtle px-4 py-3 text-sm text-text-secondary">{outcome}</p>
  {/if}
</Panel>
</div>

{#if selected}
  <ConfirmDialog open title={selected.label + "?"} message={[selected.confirmation, ...warnings].join(" ")}
    confirmLabel="Queue work" onConfirm={enqueue} onClose={() => selected = null} />
{/if}
