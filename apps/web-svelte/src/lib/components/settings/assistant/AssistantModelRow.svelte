<!--
  One kind of work as a row of the routing table: its model, a choice per connection, and an inline
  editor. Picking another connection never disables or deletes the current one. The last model
  used on each connection is remembered in this browser, so moving work back is one click;
  otherwise the editor opens on the picked connection.
-->
<script lang="ts">
  import { cubicOut } from "svelte/easing";
  import { slide } from "svelte/transition";
  import { Badge, Button, dur, prefersReducedMotion } from "@prismedia/ui-svelte";
  import type { AssistantModelAssignmentView, AssistantModelCatalogView, AssistantProviderView } from "$lib/api/generated/model";
  import { ASSISTANT_MODEL_ROLE, ASSISTANT_PROVIDER_KIND } from "$lib/api/generated/codes";
  import AssistantLabMark from "$lib/components/assistant/AssistantLabMark.svelte";
  import AssistantConnectionMark from "./AssistantConnectionMark.svelte";
  import AssistantModelRoleCard from "./AssistantModelRoleCard.svelte";
  import { EFFORT_LABELS, ROLE_LABELS, modelLab } from "./assistant-models";
  import { BILLING_LABELS, billingOf } from "./assistant-providers";

  interface Props {
    assignment: AssistantModelAssignmentView;
    /** Connections allowed to do this work. */
    providers: AssistantProviderView[];
    /** Every enabled connection, in table column order. */
    columns: AssistantProviderView[];
    catalogs: Record<string, AssistantModelCatalogView | "loading">;
    loadCatalog: (providerId: string, refresh?: boolean) => void;
    onSave: (role: string, providerId: string | null, model: string | null, effort: string | null, maxOutputTokens: number | null) => Promise<string | null>;
  }

  let { assignment, providers, columns, catalogs, loadCatalog, onSave }: Props = $props();

  /** A model picked on one connection, remembered so moving work back can restore it. */
  type Choice = { model: string; effort: string | null; maxTokens: number | null };

  const id = $props.id();
  let open = $state(false);
  let seed = $state<string | null>(null);
  let pending = $state<string | null>(null);
  let error = $state<string | null>(null);

  const label = $derived(ROLE_LABELS[assignment.role] ?? assignment.role);
  const provider = $derived(providers.find(item => item.id === assignment.providerId));
  const current = $derived(assignment.model ? assignment.providerId : null);
  const catalog = $derived(assignment.providerId ? catalogs[assignment.providerId] : undefined);
  const modelName = $derived(catalog && catalog !== "loading"
    ? catalog.models.find(item => item.id === assignment.model)?.name ?? assignment.model : assignment.model);
  const lab = $derived(assignment.model ? modelLab({ model: assignment.model, name: modelName ?? "", providerName: provider?.name ?? "",
    usesChatGptPlan: provider?.kind === ASSISTANT_PROVIDER_KIND.chatGpt }) : null);
  const fallback = $derived(assignment.fallbackRole ? ROLE_LABELS[assignment.fallbackRole] : null);
  const unset = $derived(assignment.role === ASSISTANT_MODEL_ROLE.chat ? "Not set · dialogue search only"
    : fallback ? `Uses the ${fallback} model` : "Not set");
  const motion = $derived({ duration: prefersReducedMotion() ? 0 : dur.moderate, easing: cubicOut });

  $effect(() => {
    if (assignment.providerId && catalogs[assignment.providerId] === undefined) loadCatalog(assignment.providerId);
  });

  // Remember the saved choice so a later move back to this connection restores it.
  $effect(() => {
    if (assignment.providerId && assignment.model) {
      remember(assignment.providerId, { model: assignment.model, effort: assignment.reasoningEffort ?? null,
        maxTokens: assignment.maxOutputTokens == null ? null : Number(assignment.maxOutputTokens) });
    }
  });

  function key(providerId: string) {
    return ["prismedia.assistant", assignment.role, "choice", providerId].join(".");
  }

  function remember(providerId: string, choice: Choice) {
    try { localStorage.setItem(key(providerId), JSON.stringify(choice)); } catch { /* A convenience only. */ }
  }

  function recall(providerId: string): Choice | null {
    try {
      const value = JSON.parse(localStorage.getItem(key(providerId)) ?? "null");
      return value && typeof value.model === "string" ? value : null;
    } catch {
      return null;
    }
  }

  function allowed(column: AssistantProviderView) {
    return providers.some(item => item.id === column.id && item.enabled);
  }

  function edit(providerId: string | null) {
    seed = providerId;
    error = null;
    open = true;
  }

  function close() {
    open = false;
    seed = null;
  }

  async function choose(column: AssistantProviderView) {
    if (pending) return;
    if (column.id === current) {
      if (!open) edit(null);
      return;
    }
    const choice = recall(column.id);
    if (!choice) {
      edit(column.id);
      return;
    }
    pending = column.id;
    error = await onSave(assignment.role, column.id, choice.model, choice.effort, choice.maxTokens);
    pending = null;
    if (error) edit(column.id);
    else close();
  }

  async function save(role: string, providerId: string | null, model: string | null, effort: string | null, maxTokens: number | null) {
    const result = await onSave(role, providerId, model, effort, maxTokens);
    if (!result) close();
    return result;
  }
</script>

<div class="routing-row" id={`assistant-role-${assignment.role}`}>
  <div class="routing-work">
    <span class="font-heading text-sm font-medium text-text-primary">{label}</span>
  </div>

  <div class="routing-model min-w-0">
    {#if assignment.model && lab}
      <span class="flex min-w-0 items-center gap-2 text-sm">
        <AssistantLabMark {lab} size="sm" />
        <span class="truncate text-text-primary" title={assignment.model}>{modelName}</span>
        {#if assignment.reasoningEffort}<span class="shrink-0 tabular-nums text-mono-sm text-text-muted">{EFFORT_LABELS[assignment.reasoningEffort] ?? assignment.reasoningEffort}</span>{/if}
        {#if provider && !provider.enabled}<Badge>Connection off</Badge>{/if}
      </span>
    {:else}
      <span class="text-sm text-text-muted">{unset}</span>
    {/if}
  </div>

  <div class="routing-choices" role="group" aria-label={`${label} connection`}>
    {#each columns as column (column.id)}
      {@const active = column.id === current}
      {#if allowed(column)}
        <Button variant="ghost" class="routing-cell" aria-pressed={active} aria-busy={pending === column.id}
          aria-label={`${label} on ${column.name}, ${BILLING_LABELS[billingOf(column)]}`}
          data-state={pending === column.id ? "pending" : active ? "on" : open && seed === column.id ? "target" : "off"} disabled={!!pending && pending !== column.id}
          onclick={() => void choose(column)}>
          <span class="routing-dot" aria-hidden="true"></span>
          <span class="routing-cell-text">
            <AssistantConnectionMark provider={column} size="sm" class="size-5 rounded-xs border-0 bg-transparent" />
            <span class="truncate">{column.name}</span>
            <span class="tabular-nums text-mono-sm text-text-muted">{BILLING_LABELS[billingOf(column)]}</span>
          </span>
        </Button>
      {:else}
        <span class="routing-cell routing-cell-off">
          <span aria-hidden="true">—</span><span class="sr-only">{column.name} can’t do {label.toLowerCase()} work</span>
        </span>
      {/if}
    {/each}
  </div>

  <div class="routing-action">
    <Button variant="secondary" size="sm" aria-expanded={open} aria-controls={`${id}-editor`} aria-label={`${open ? "Close" : assignment.model ? "Change" : "Choose"} ${label} model`}
      onclick={() => (open ? close() : edit(null))}>
      {open ? "Close" : assignment.model ? "Change" : "Choose"}
    </Button>
  </div>

  {#if error && !open}<p class="routing-detail text-mono-sm text-error-text" role="alert">{error}</p>{/if}
  {#if open}
    <div id={`${id}-editor`} class="routing-detail" transition:slide={motion}>
      {#key `${seed}|${assignment.providerId}|${assignment.model}`}
        <AssistantModelRoleCard {assignment} {providers} {catalogs} {loadCatalog} initialProviderId={seed}
          onSave={save} onCancel={close} />
      {/key}
    </div>
  {/if}
</div>
