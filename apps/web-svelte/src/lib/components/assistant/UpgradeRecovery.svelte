<script lang="ts">
  import { Button, Panel } from "@prismedia/ui-svelte";
  import { listSeriesOptimizations } from "$lib/api/generated/prismedia";
  import type { SeriesOptimizationView } from "$lib/api/generated/model";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import UpgradeChanges from "./UpgradeChanges.svelte";
  import { useSession } from "$lib/stores/session.svelte";

  const session = useSession();
  const nsfw = useNsfw();
  let plans = $state.raw<SeriesOptimizationView[]>([]);
  let error = $state(false);
  let generation = 0;
  async function refresh() {
    const run = ++generation;
    try {
      const result = unwrapGenerated<SeriesOptimizationView[]>(await listSeriesOptimizations({ showNsfw: nsfw.mode !== "off" }), "Couldn’t load originals.");
      if (run === generation) { plans = result.filter(item => item.changes.some(change => change.restoreUntil)); error = false; }
    } catch { if (run === generation) error = true; }
  }
  $effect(() => {
    nsfw.mode;
    plans = [];
    void refresh();
    return () => { generation++; };
  });
</script>

{#if error}
  <p role="alert">Couldn’t read episode trash. <Button size="sm" onclick={refresh}>Retry</Button></p>
{:else if plans.length}
  <Panel class="mt-4 p-4">
    <h3 class="font-heading font-semibold">Episode trash</h3>
    <p class="my-2 text-sm text-text-secondary">Originals are recoverable for 30 days, even with AI off.</p>
    {#each plans as plan (plan.seriesId)}
      <h4 class="py-2 text-sm font-medium">{plan.title}</h4>
      <UpgradeChanges allowComparison={session.ai?.enabled === true} seriesId={plan.seriesId} changes={plan.changes.filter(item => item.restoreUntil)} onrestore={refresh} />
    {/each}
  </Panel>
{/if}
