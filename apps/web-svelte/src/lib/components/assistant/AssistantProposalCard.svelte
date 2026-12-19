<!--
  A change the assistant proposed. Nothing has happened yet: Approve applies it as the person,
  through the same server checks as the equivalent button elsewhere; Decline drops it. The card
  keeps the decision it receives, and a reloaded conversation shows the stored decision.
-->
<script lang="ts">
  import { Check, CircleAlert, Download, Eye, EyeOff, FolderPlus, Heart, HeartOff, LoaderCircle, Star, X } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import type { AssistantProposalView } from "$lib/api/generated/model";
  import { ASSISTANT_ACTION_KIND, ASSISTANT_PROPOSAL_STATUS } from "$lib/api/generated/codes";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import AssistantArtwork from "./AssistantArtwork.svelte";

  interface Props {
    proposal: AssistantProposalView;
    /** Approves or declines; resolves with the decided proposal. */
    decide: (id: string, approve: boolean) => Promise<AssistantProposalView>;
    onnavigate?: () => void;
  }

  let { proposal, decide, onnavigate }: Props = $props();

  const SHOWN = 4;

  let decided = $state<AssistantProposalView | null>(null);
  let pending = $state<"approve" | "decline" | null>(null);
  let error = $state<string | null>(null);

  const current = $derived(decided ?? proposal);
  const status = $derived(current.status);
  const open = $derived(status === ASSISTANT_PROPOSAL_STATUS.pending);
  const targets = $derived(current.targets);
  const more = $derived(Math.max(0, targets.length - SHOWN));

  const Icon = $derived.by(() => {
    const values = current.values;
    switch (current.action) {
      case ASSISTANT_ACTION_KIND.setWatched: return values.watched === false ? EyeOff : Eye;
      case ASSISTANT_ACTION_KIND.setFavorite: return values.favorite === false ? HeartOff : Heart;
      case ASSISTANT_ACTION_KIND.rate: return Star;
      case ASSISTANT_ACTION_KIND.addToCollection: return FolderPlus;
      case ASSISTANT_ACTION_KIND.request: return Download;
      default: return Check;
    }
  });

  const hue = $derived.by(() => {
    switch (current.action) {
      case ASSISTANT_ACTION_KIND.setWatched: return "var(--color-material-spectrum-green)";
      case ASSISTANT_ACTION_KIND.setFavorite: return "var(--color-material-spectrum-magenta)";
      case ASSISTANT_ACTION_KIND.rate: return "var(--color-material-spectrum-yellow)";
      case ASSISTANT_ACTION_KIND.addToCollection: return "var(--color-material-spectrum-violet)";
      default: return "var(--color-material-spectrum-cyan)";
    }
  });

  const outcome = $derived.by(() => {
    switch (status) {
      case ASSISTANT_PROPOSAL_STATUS.applied: return current.result ?? "Done.";
      case ASSISTANT_PROPOSAL_STATUS.declined: return "Declined";
      case ASSISTANT_PROPOSAL_STATUS.failed: return current.result ?? "Couldn’t apply this.";
      default: return null;
    }
  });

  async function choose(approve: boolean) {
    if (pending || !open) return;
    pending = approve ? "approve" : "decline";
    error = null;
    try {
      decided = await decide(current.id, approve);
    } catch (cause) {
      error = cause instanceof Error ? cause.message : "Couldn’t reach the server.";
    } finally {
      pending = null;
    }
  }
</script>

<article
  class="assistant-proposal rounded-md border bg-surface-1 p-3"
  class:border-border-subtle={!open}
  data-open={open ? "" : undefined}
  data-status={status}
  style:--assistant-hue={hue}
  aria-label={`Proposed: ${current.summary}`}
>
  <div class="flex items-start gap-3">
    <span class="assistant-proposal-icon grid size-8 shrink-0 place-items-center rounded-sm bg-surface-2 text-text-secondary">
      <Icon class="size-4" aria-hidden="true" />
    </span>
    <div class="min-w-0 flex-1">
      <p class="font-heading text-sm font-semibold text-text-primary">{current.summary}</p>
      {#if current.action === ASSISTANT_ACTION_KIND.rate && current.values.rating}
        <p class="mt-0.5 flex gap-0.5 text-text-secondary" aria-label={`${current.values.rating} of 5 stars`}>
          {#each [1, 2, 3, 4, 5] as star (star)}
            <Star class={`size-3.5 ${star <= Number(current.values.rating) ? "fill-current" : "opacity-30"}`} aria-hidden="true" />
          {/each}
        </p>
      {/if}
    </div>
  </div>

  {#if targets.length}
    <ul class="mt-2.5 flex flex-col gap-1.5">
      {#each targets.slice(0, SHOWN) as target (target.entityId)}
        {@const href = resolveEntityHref(target.kind, target.entityId)}
        <li class="flex min-w-0 items-center gap-2.5">
          <AssistantArtwork entityId={target.entityId} class="w-12 shrink-0" />
          <div class="min-w-0">
            {#if href}
              <a {href} class="block truncate text-sm text-text-primary hover:underline" onclick={() => onnavigate?.()}>{target.title}</a>
            {:else}
              <span class="block truncate text-sm text-text-primary">{target.title}</span>
            {/if}
            {#if target.detail}<span class="block truncate text-mono-sm text-text-muted">{target.detail}</span>{/if}
          </div>
        </li>
      {/each}
    </ul>
    {#if more}
      <p class="mt-1.5 text-mono-sm text-text-muted">+{more} more</p>
    {/if}
  {/if}

  <div class="mt-3 flex flex-wrap items-center gap-2">
    {#if open}
      <Button size="sm" disabled={pending !== null} onclick={() => choose(true)}>
        {#if pending === "approve"}<LoaderCircle class="size-3.5 animate-spin" aria-hidden="true" />{:else}<Check class="size-3.5" aria-hidden="true" />{/if}
        Approve
      </Button>
      <Button size="sm" variant="ghost" disabled={pending !== null} onclick={() => choose(false)}>
        <X class="size-3.5" aria-hidden="true" />Decline
      </Button>
    {:else}
      <span
        class="flex items-center gap-1.5 text-mono-sm"
        class:text-text-secondary={status === ASSISTANT_PROPOSAL_STATUS.applied}
        class:text-text-muted={status === ASSISTANT_PROPOSAL_STATUS.declined}
        class:text-error-text={status === ASSISTANT_PROPOSAL_STATUS.failed}
        role="status"
      >
        {#if status === ASSISTANT_PROPOSAL_STATUS.applied}<Check class="size-3.5" aria-hidden="true" />
        {:else if status === ASSISTANT_PROPOSAL_STATUS.failed}<CircleAlert class="size-3.5" aria-hidden="true" />
        {:else}<X class="size-3.5" aria-hidden="true" />{/if}
        {outcome}
      </span>
    {/if}
  </div>
  {#if error}
    <p class="mt-1.5 text-sm text-error-text" role="alert">{error}</p>
  {/if}
</article>
