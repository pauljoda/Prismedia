<script lang="ts">
  import { goto } from "$app/navigation";
  import { Button } from "@prismedia/ui-svelte";
  import { IDENTIFY_QUEUE_STATE } from "$lib/api/generated/codes";
  import type { MetadataFrameCheck, MetadataReview } from "$lib/api/generated/model";
  import { fetchOptionalIdentifyQueueItemStatus, requestIdentifySearch } from "$lib/api/identify-client";
  import { clock } from "$lib/assistant/assistant-messages";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import { playVideoMoment } from "$lib/entities/play-episode";
  import { useNsfw } from "$lib/nsfw/store.svelte";

  let { row, check }: { row: MetadataReview; check: MetadataFrameCheck } = $props();
  const nsfw = useNsfw();
  let search = $state("");
  const titles = $derived([...new Set(check.samples.map(frame => frame.title).filter((title): title is string => !!title))]);

  async function identify() {
    const id = row.entityId;
    const current = await fetchOptionalIdentifyQueueItemStatus(id);
    if (!current || current.state === IDENTIFY_QUEUE_STATE.done || current.state === IDENTIFY_QUEUE_STATE.deleted || current.state === IDENTIFY_QUEUE_STATE.error) {
      await requestIdentifySearch(id, null, { title: search, requireChoice: true }, nsfw.mode === "off");
    }
    await goto(`/identify/${id}?returnId=${id}`);
  }
</script>

<details class="min-w-0 text-text-secondary [overflow-wrap:anywhere]">
  <summary class="cursor-pointer text-text-primary">Video evidence · {check.samples.length ? check.samples.length + (check.samples.length === 1 ? " frame" : " frames") : "No observations"}</summary>
  <p class="mt-2 text-xs">{[check.provider, check.model, check.status].filter(Boolean).join(" · ")}</p>
  <ol class="mt-1 divide-y divide-border-subtle">
    {#each check.samples as frame}
      {@const at = clock(frame.seconds)}
      {@const text = [frame.title, frame.year, frame.season != null && "Season " + frame.season,
        frame.episode != null && "Episode " + frame.episode].filter(Boolean).join(" · ")}
      <li class="flex items-baseline gap-3 py-2">
        {#if row.stale}
          <span class="tabular-nums text-xs">{at}</span>
        {:else}
          <Button size="sm" variant="secondary" class="shrink-0 tabular-nums" aria-label={"Play " + row.title + " at " + at}
            onclick={() => playVideoMoment(row.kind, row.entityId, Number(frame.seconds))}>{at}</Button>
        {/if}
        <div class="min-w-0 space-y-1">
          {#if frame.uncertain}<p class="text-xs">Uncertain reading</p>{/if}
          {#if text}<p class="text-text-primary">{text}</p>{/if}
          {#if frame.credits.length}<p>Credits · {frame.credits.join(", ")}</p>{/if}
          {#if frame.details.length}<p>{frame.details.join(", ")}</p>{/if}
          {#if !text && !frame.credits.length && !frame.details.length}<p>No identifying details</p>{/if}
        </div>
      </li>
    {/each}
  </ol>
  {#if !row.stale && !row.dismissedAt && !row.undoneAt && !row.description && !row.classification && !row.additions?.length && titles.length}
    <div class="mt-1 flex flex-wrap gap-2">
      {#each titles as title}
        <Button size="sm" variant="secondary" class="max-w-full" onclick={() => search = title}>
          <span class="truncate">Search Identify for “{title}”</span>
        </Button>
      {/each}
    </div>
  {/if}
</details>

{#if search}
  <ConfirmDialog open title="Search by the printed title?"
    message={`Check the reading “${search}” for ${row.title}. Your enabled Identify plugins will receive the title. Review results before applying changes. If a review is already open, you’ll return to it without starting another search.`}
    confirmLabel="Search plugins" onConfirm={identify} onClose={() => search = ""} />
{/if}
