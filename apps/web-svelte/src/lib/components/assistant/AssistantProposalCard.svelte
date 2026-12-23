<!--
  A change the assistant proposed. Nothing has happened yet: Approve applies it as the person,
  through the same server checks as the equivalent button elsewhere; Decline drops it. The card
  keeps the decision it receives, and a reloaded conversation shows the stored decision. An
  applied change the server can reverse offers Undo. An app command shows the exact request it
  will send, and a delete is marked as permanent. A change that goes to a metadata provider wears
  that provider's logo.
-->
<script lang="ts">
  import { Check, ChevronRight, CircleAlert, Download, Eye, EyeOff, FolderMinus, FolderPlus, Heart, HeartOff, LoaderCircle, Minus, PencilLine, Plus, Settings2, Star, TerminalSquare, Trash2, Undo2, X } from "@lucide/svelte";
  import { Badge, Button, buttonVariants, cn } from "@prismedia/ui-svelte";
  import type { AssistantProposalView } from "$lib/api/generated/model";
  import { ASSISTANT_ACTION_KIND, ASSISTANT_PROPOSAL_STATUS, METADATA_PATCH_FIELD } from "$lib/api/generated/codes";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import { getGetPluginIconUrl } from "$lib/api/generated/prismedia";
  import { proposalProvider, requestReviewHref } from "$lib/assistant/assistant-providers";
  import PluginIcon from "$lib/components/plugins/PluginIcon.svelte";
  import AssistantProviderSummary from "./AssistantProviderSummary.svelte";
  import AssistantSettingComparison from "./AssistantSettingComparison.svelte";
  import AssistantArtwork from "./AssistantArtwork.svelte";

  interface Props {
    proposal: AssistantProposalView;
    /** Approves or declines; resolves with the decided proposal. */
    decide: (id: string, approve: boolean) => Promise<AssistantProposalView>;
    /** Reverses an applied change; resolves with the undone proposal. */
    undo?: (id: string) => Promise<AssistantProposalView>;
    onnavigate?: () => void;
  }

  let { proposal, decide, undo, onnavigate }: Props = $props();

  /** HTTP verb of an app command that removes something; such a change cannot be undone. */
  const DELETE_METHOD = "DELETE";

  const SHOWN = 4;

  const DETAIL_LABELS: Record<string, string> = {
    [METADATA_PATCH_FIELD.title]: "Title",
    [METADATA_PATCH_FIELD.description]: "Description",
    [METADATA_PATCH_FIELD.dates]: "Release date",
  };

  let decided = $state<AssistantProposalView | null>(null);
  let pending = $state<"approve" | "decline" | "undo" | null>(null);
  let bodyOpen = $state(false);
  let showAll = $state(false);
  let error = $state<string | null>(null);

  const current = $derived(decided ?? proposal);
  const status = $derived(current.status);
  const open = $derived(status === ASSISTANT_PROPOSAL_STATUS.pending);
  const targets = $derived(current.targets);
  const more = $derived(Math.max(0, targets.length - SHOWN));
  const command = $derived(current.action === ASSISTANT_ACTION_KIND.appCommand ? (current.values.command ?? null) : null);
  const setting = $derived(current.action === ASSISTANT_ACTION_KIND.setSetting ? current.values.setting : null);
  const details = $derived(current.action === ASSISTANT_ACTION_KIND.editDetails ? (current.values.details ?? null) : null);
  const provider = $derived(proposalProvider(current));
  /** The exact provider record a request card asks for. */
  const requested = $derived(current.values.provider?.title ?? null);
  const requestedHref = $derived(requested && targets[0] ? resolveEntityHref(targets[0].kind, targets[0].entityId) : undefined);
  const destructive = $derived(command?.method === DELETE_METHOD);
  const body = $derived(command?.body == null ? null : JSON.stringify(command.body, null, 2));
  const canUndo = $derived(Boolean(undo) && status === ASSISTANT_PROPOSAL_STATUS.applied && current.canUndo === true);

  const Icon = $derived.by(() => {
    const values = current.values;
    switch (current.action) {
      case ASSISTANT_ACTION_KIND.setWatched: return values.watched === false ? EyeOff : Eye;
      case ASSISTANT_ACTION_KIND.setFavorite: return values.favorite === false ? HeartOff : Heart;
      case ASSISTANT_ACTION_KIND.rate: return Star;
      case ASSISTANT_ACTION_KIND.addToCollection: return FolderPlus;
      case ASSISTANT_ACTION_KIND.removeFromCollection: return FolderMinus;
      case ASSISTANT_ACTION_KIND.editDetails: return PencilLine;
      case ASSISTANT_ACTION_KIND.request: return Download;
      case ASSISTANT_ACTION_KIND.setSetting: return Settings2;
      case ASSISTANT_ACTION_KIND.appCommand: return destructive ? Trash2 : TerminalSquare;
      default: return Check;
    }
  });

  const hue = $derived.by(() => {
    switch (current.action) {
      case ASSISTANT_ACTION_KIND.setWatched: return "var(--color-paper-green)";
      case ASSISTANT_ACTION_KIND.setFavorite: return "var(--color-paper-pink)";
      case ASSISTANT_ACTION_KIND.rate: return "var(--color-paper-butter)";
      case ASSISTANT_ACTION_KIND.addToCollection:
      case ASSISTANT_ACTION_KIND.removeFromCollection: return "var(--color-paper-violet)";
      case ASSISTANT_ACTION_KIND.appCommand: return destructive ? "var(--color-paper-coral)" : "var(--color-paper-blue)";
      default: return "var(--color-paper-sky)";
    }
  });

  const outcome = $derived.by(() => {
    switch (status) {
      case ASSISTANT_PROPOSAL_STATUS.applying: return "Approved. Completion hasn’t been confirmed yet.";
      case ASSISTANT_PROPOSAL_STATUS.applied: return current.result ?? "Done.";
      case ASSISTANT_PROPOSAL_STATUS.declined: return "Declined";
      case ASSISTANT_PROPOSAL_STATUS.failed: return current.result ?? "Couldn’t apply this.";
      case ASSISTANT_PROPOSAL_STATUS.undone: return current.result ?? "Undone";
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

  async function reverse() {
    if (pending || !canUndo || !undo) return;
    pending = "undo";
    error = null;
    try {
      decided = await undo(current.id);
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
  data-destructive={destructive ? "" : undefined}
  style:--assistant-hue={hue}
  aria-label={`Proposed: ${current.summary}`}
>
  <div class="flex items-start gap-3">
    {#if provider}
      <PluginIcon name={provider.name} iconUrl={getGetPluginIconUrl(provider.id)} class="size-8" />
    {:else}
      <span class="assistant-proposal-icon grid size-8 shrink-0 place-items-center rounded-sm bg-surface-2 text-text-secondary">
        <Icon class="size-4" aria-hidden="true" />
      </span>
    {/if}
    <div class="min-w-0 flex-1">
      {#if requested}
        <p class="mb-0.5 text-mono-sm text-text-muted">{requested.providerName}</p>
      {/if}
      {#if setting}
        <p class="mb-0.5 text-mono-sm text-text-muted">{setting.group} · Server setting</p>
      {/if}
      <p class="font-heading text-sm font-semibold text-text-primary">{current.summary}</p>
      {#if setting}
        <p class="mt-0.5 text-sm text-text-secondary">{setting.description}</p>
      {/if}
      {#if current.action === ASSISTANT_ACTION_KIND.rate && current.values.rating}
        <p class="mt-0.5 flex gap-0.5 text-text-secondary" aria-label={`${current.values.rating} of 5 stars`}>
          {#each [1, 2, 3, 4, 5] as star (star)}
            <Star class={`size-3.5 ${star <= Number(current.values.rating) ? "fill-current" : "opacity-30"}`} aria-hidden="true" />
          {/each}
        </p>
      {/if}
      {#if command}
        <p class="mt-0.5 text-sm text-text-secondary">{command.actionSummary}</p>
      {/if}
    </div>
  </div>

  {#if setting}
    <AssistantSettingComparison {setting}
      approved={status === ASSISTANT_PROPOSAL_STATUS.applied || status === ASSISTANT_PROPOSAL_STATUS.undone} />
    {#if setting.applyHint}
      <p class="mt-2 text-mono-sm text-text-muted">{setting.applyHint}</p>
    {/if}
  {/if}

  {#if details}
    {#if details.changes.length}
      <dl class="mt-2.5 flex flex-col divide-y divide-border-subtle rounded-sm border border-border-subtle bg-surface-2/60">
        {#each details.changes as change (change.field)}
          <div class="px-3 py-2 text-sm [overflow-wrap:anywhere]">
            <dt class="text-mono-sm text-text-muted">{DETAIL_LABELS[change.field] ?? change.field}</dt>
            {#if change.before}<dd class="mt-0.5 text-text-muted line-through">{change.before}</dd>{/if}
            <dd class="mt-0.5 font-semibold text-text-primary">{change.after}</dd>
          </div>
        {/each}
      </dl>
    {/if}
    {#if details.addTags.length || details.removeTags.length}
      <ul class="mt-2.5 flex flex-wrap gap-1.5" aria-label="Tags">
        {#each details.addTags as tag (tag)}
          <li><Badge class="gap-1"><Plus class="size-3" aria-label="Add" />{tag}</Badge></li>
        {/each}
        {#each details.removeTags as tag (tag)}
          <li><Badge class="gap-1 text-text-muted"><Minus class="size-3" aria-label="Remove" /><span class="line-through">{tag}</span></Badge></li>
        {/each}
      </ul>
    {/if}
  {/if}

  {#if command}
    <div class="mt-2.5 overflow-hidden rounded-sm border border-border-subtle bg-surface-2/60">
      <div class="flex min-w-0 items-start gap-2 px-2.5 py-1.5 tabular-nums text-mono-sm">
        <span class="assistant-method shrink-0 rounded-xs px-1.5 py-0.5 font-semibold" data-method={command.method}>{command.method}</span>
        <span class="min-w-0 [overflow-wrap:anywhere] text-text-secondary">{command.path}</span>
      </div>
      {#if body}
        <Button variant="ghost" size="xs" class="h-7 w-full justify-start gap-1 rounded-none border-t border-border-subtle px-2.5 tabular-nums text-mono-sm text-text-muted"
          aria-expanded={bodyOpen} onclick={() => (bodyOpen = !bodyOpen)}>
          <ChevronRight class={`size-3 transition-transform ${bodyOpen ? "rotate-90" : ""}`} aria-hidden="true" />Request body
        </Button>
        {#if bodyOpen}
          <pre class="max-h-60 overflow-auto border-t border-border-subtle px-2.5 py-2 tabular-nums text-mono-sm whitespace-pre-wrap text-text-secondary">{body}</pre>
        {/if}
      {/if}
    </div>
    {#if open && destructive}
      <p class="mt-1.5 flex items-center gap-1.5 text-mono-sm text-error-text"><CircleAlert class="size-3.5" aria-hidden="true" />Can’t be undone</p>
    {/if}
  {/if}

  {#if open && current.values.series}
    <p class="mt-2 text-sm text-text-secondary">Approval starts searches and monitoring for the listed episodes. Downloads may start automatically. This can’t be undone in chat.</p>
  {/if}

  {#if requested}
    <div class="mt-2.5"><AssistantProviderSummary title={requested} href={requestedHref} {onnavigate} /></div>
  {:else if targets.length}
    <ul class="mt-2.5 flex max-h-80 flex-col gap-1.5 overflow-y-auto">
      {#each targets.slice(0, showAll ? targets.length : SHOWN) as target (target.entityId)}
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
      <Button variant="ghost" size="xs" class="mt-1.5" aria-expanded={showAll} onclick={() => (showAll = !showAll)}>
        {showAll ? "Show fewer titles" : `Show all ${targets.length} titles`}
      </Button>
    {/if}
  {/if}

  <div class="mt-3 flex flex-wrap items-center gap-2">
    {#if open}
      <Button size="sm" variant={destructive ? "destructive" : "default"} disabled={pending !== null} onclick={() => choose(true)}>
        {#if pending === "approve"}<LoaderCircle class="size-3.5 animate-spin" aria-hidden="true" />{:else}<Check class="size-3.5" aria-hidden="true" />{/if}
        Approve
      </Button>
      <Button size="sm" variant="ghost" disabled={pending !== null} onclick={() => choose(false)}>
        <X class="size-3.5" aria-hidden="true" />Decline
      </Button>
      {#if requested}
        <a href={requestReviewHref(requested.request)} class={cn(buttonVariants({ size: "sm", variant: "ghost" }), "ml-auto")}
          onclick={() => onnavigate?.()}>Choose options</a>
      {/if}
    {:else}
      <span
        class="flex items-center gap-1.5 text-mono-sm"
        class:text-text-secondary={status === ASSISTANT_PROPOSAL_STATUS.applied}
        class:text-text-muted={status === ASSISTANT_PROPOSAL_STATUS.declined || status === ASSISTANT_PROPOSAL_STATUS.undone}
        class:text-error-text={status === ASSISTANT_PROPOSAL_STATUS.failed}
        role="status"
      >
        {#if status === ASSISTANT_PROPOSAL_STATUS.applied}<Check class="size-3.5" aria-hidden="true" />
        {:else if status === ASSISTANT_PROPOSAL_STATUS.applying}<LoaderCircle class="size-3.5 motion-safe:animate-spin" aria-hidden="true" />
        {:else if status === ASSISTANT_PROPOSAL_STATUS.failed}<CircleAlert class="size-3.5" aria-hidden="true" />
        {:else if status === ASSISTANT_PROPOSAL_STATUS.undone}<Undo2 class="size-3.5" aria-hidden="true" />
        {:else}<X class="size-3.5" aria-hidden="true" />{/if}
        {outcome}
      </span>
      {#if canUndo}
        <Button size="xs" variant="ghost" class="ml-auto gap-1 text-text-muted" disabled={pending !== null} onclick={reverse}>
          {#if pending === "undo"}<LoaderCircle class="size-3 animate-spin" aria-hidden="true" />{:else}<Undo2 class="size-3" aria-hidden="true" />{/if}
          Undo
        </Button>
      {/if}
    {/if}
  </div>
  {#if error}
    <p class="mt-1.5 text-sm text-error-text" role="alert">{error}</p>
  {/if}
</article>
