<!--
  One kind of work as a settings row: the model in use, how it is billed, and an inline editor.
  When both a ChatGPT plan and an API connection can do the work, a two-way switch moves between
  them without disabling or deleting either; the last model picked on each connection is
  remembered in this browser, so switching back is one click.
-->
<script lang="ts">
  import { Badge, Button, ToggleGroup } from "@prismedia/ui-svelte";
  import type { AssistantModelAssignmentView, AssistantModelCatalogView, AssistantProviderView } from "$lib/api/generated/model";
  import { ASSISTANT_MODEL_ROLE } from "$lib/api/generated/codes";
  import SettingsRow from "../SettingsRow.svelte";
  import AssistantModelRoleCard from "./AssistantModelRoleCard.svelte";
  import { ROLE_LABELS } from "./assistant-models";
  import { BILLING_DETAILS, BILLING_LABELS, billingOf, type AssistantBilling } from "./assistant-providers";

  interface Props {
    assignment: AssistantModelAssignmentView;
    /** Connections allowed to do this work. */
    providers: AssistantProviderView[];
    catalogs: Record<string, AssistantModelCatalogView | "loading">;
    loadCatalog: (providerId: string, refresh?: boolean) => void;
    onSave: (role: string, providerId: string | null, model: string | null, effort: string | null, maxOutputTokens: number | null) => Promise<string | null>;
  }

  let { assignment, providers, catalogs, loadCatalog, onSave }: Props = $props();

  /** A model picked on one connection, remembered so a mode switch can restore it. */
  type Choice = { model: string; effort: string | null; maxTokens: number | null };

  const MODES: AssistantBilling[] = ["plan", "api"];
  const id = $props.id();
  let open = $state(false);
  let seed = $state<string | null>(null);
  let switching = $state(false);
  let error = $state<string | null>(null);

  const label = $derived(ROLE_LABELS[assignment.role] ?? assignment.role);
  const provider = $derived(providers.find(item => item.id === assignment.providerId));
  const enabled = $derived(providers.filter(item => item.enabled));
  const modes = $derived(MODES.filter(mode => enabled.some(item => billingOf(item) === mode)));
  // Chat always shows the plan/API switch; other work shows it while its editor is open.
  const showModes = $derived(modes.length > 1 && (assignment.role === ASSISTANT_MODEL_ROLE.chat || open));
  const active = $derived(assignment.model && provider ? billingOf(provider) : null);
  const seededMode = $derived(open && seed ? billingOf(providers.find(item => item.id === seed) ?? { kind: "" }) : null);
  const catalog = $derived(assignment.providerId ? catalogs[assignment.providerId] : undefined);
  const modelName = $derived(catalog && catalog !== "loading"
    ? catalog.models.find(item => item.id === assignment.model)?.name ?? assignment.model : assignment.model);
  const fallback = $derived(assignment.fallbackRole ? ROLE_LABELS[assignment.fallbackRole] : null);
  const unset = $derived(assignment.role === ASSISTANT_MODEL_ROLE.chat ? "Not set · dialogue search only"
    : fallback ? `Not set · uses the ${fallback} model` : "Not set");

  $effect(() => {
    if (assignment.providerId && catalogs[assignment.providerId] === undefined) loadCatalog(assignment.providerId);
  });

  // Remember the saved choice so a later switch back to this connection restores it.
  $effect(() => {
    if (assignment.providerId && assignment.model && provider) {
      remember(provider, { model: assignment.model, effort: assignment.reasoningEffort ?? null, maxTokens: assignment.maxOutputTokens == null ? null : Number(assignment.maxOutputTokens) });
    }
  });

  function key(...parts: string[]) {
    return ["prismedia.assistant", assignment.role, ...parts].join(".");
  }

  function remember(target: AssistantProviderView, choice: Choice) {
    try {
      localStorage.setItem(key("choice", target.id), JSON.stringify(choice));
      localStorage.setItem(key("mode", billingOf(target)), target.id);
    } catch {
      // Remembering is a convenience only.
    }
  }

  function recall(target: AssistantProviderView): Choice | null {
    try {
      const value = JSON.parse(localStorage.getItem(key("choice", target.id)) ?? "null");
      return value && typeof value.model === "string" ? value : null;
    } catch {
      return null;
    }
  }

  function preferred(mode: AssistantBilling): AssistantProviderView | undefined {
    const candidates = enabled.filter(item => billingOf(item) === mode);
    let last: string | null = null;
    try { last = localStorage.getItem(key("mode", mode)); } catch { last = null; }
    return candidates.find(item => item.id === last) ?? candidates[0];
  }

  function edit(providerId: string | null) {
    seed = providerId;
    error = null;
    open = true;
  }

  async function switchTo(mode: string) {
    if (!mode || mode === active || switching) return;
    const target = preferred(mode as AssistantBilling);
    if (!target) return;
    const choice = recall(target);
    if (!choice) {
      edit(target.id);
      return;
    }
    switching = true;
    error = await onSave(assignment.role, target.id, choice.model, choice.effort, choice.maxTokens);
    switching = false;
    if (error) edit(target.id);
  }

  async function save(role: string, providerId: string | null, model: string | null, effort: string | null, maxTokens: number | null) {
    const result = await onSave(role, providerId, model, effort, maxTokens);
    if (!result) {
      open = false;
      seed = null;
    }
    return result;
  }
</script>

<SettingsRow {label} id={`assistant-role-${assignment.role}`}>
  {#snippet badge()}
    {#if active}<Badge>{BILLING_LABELS[active]}</Badge>{/if}
  {/snippet}
  {#snippet description()}
    {#if assignment.model}
      <span class="text-text-primary">{modelName}</span><span class="text-text-muted">{" · "}{provider?.name ?? "Unavailable connection"}</span>{#if provider && !provider.enabled}<span class="text-text-muted">{" · "}connection off</span>{/if}
    {:else}
      {unset}
    {/if}
  {/snippet}
  <Button variant="secondary" size="sm" aria-expanded={open} aria-controls={`${id}-editor`}
    onclick={() => (open ? (open = false, seed = null) : edit(null))}>
    {open ? "Close" : assignment.model ? "Change" : "Choose"}
  </Button>
  {#snippet detail()}
    {#if showModes || open || error}
    <div class="flex flex-col gap-3">
      {#if showModes}
        <ToggleGroup.Root type="single" variant="outline" spacing={2} aria-label={`${label} billing`}
          class="grid w-full grid-cols-2 items-stretch sm:max-w-xl" disabled={switching}
          bind:value={() => seededMode ?? active ?? "", value => void switchTo(value)}>
          {#each modes as mode (mode)}
            <ToggleGroup.Item value={mode}
              class="h-full min-w-0 flex-col items-start justify-start gap-0.5 whitespace-normal px-3 py-2 text-left data-[state=on]:border-border-accent data-[state=on]:bg-surface-3 data-[state=on]:shadow-[inset_3px_0_0_var(--color-text-secondary)]">
              <span class="text-control font-medium text-text-primary">{BILLING_LABELS[mode]}</span>
              <span class="text-caption text-text-muted">{BILLING_DETAILS[mode]}</span>
            </ToggleGroup.Item>
          {/each}
        </ToggleGroup.Root>
      {/if}
      {#if error && !open}<p class="text-mono-sm text-error-text" role="alert">{error}</p>{/if}
      {#if open}
        <div id={`${id}-editor`}>
          {#key `${seed}|${assignment.providerId}|${assignment.model}`}
            <AssistantModelRoleCard {assignment} {providers} {catalogs} {loadCatalog} initialProviderId={seed}
              onSave={save} onCancel={() => { open = false; seed = null; }} />
          {/key}
        </div>
      {/if}
    </div>
    {/if}
  {/snippet}
</SettingsRow>
