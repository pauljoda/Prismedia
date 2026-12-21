<!--
  Inline editor for the model behind one kind of work on one connection. The routing table picks
  the connection, so the editor names it and offers only its models that can do the work; a
  connection chooser appears only when nothing has been picked yet.
-->
<script lang="ts">
  import { untrack } from "svelte";
  import { RefreshCw } from "@lucide/svelte";
  import AssistantModelMenu from "$lib/components/assistant/AssistantModelMenu.svelte";
  import { Badge, Button, Label, Select, ToggleGroup } from "@prismedia/ui-svelte";
  import type { AssistantModelAssignmentView, AssistantModelCatalogView, AssistantProviderView } from "$lib/api/generated/model";
  import { ASSISTANT_EGRESS_CATEGORY, ASSISTANT_MODEL_ROLE, ASSISTANT_PROVIDER_KIND, ASSISTANT_REASONING_EFFORT } from "$lib/api/generated/codes";
  import { TextField } from "$lib/components/forms";
  import { CAPABILITY_LABELS, EFFORT_LABELS, ROLE_LABELS, isCompatible } from "./assistant-models";
  import { BILLING_LABELS, billingOf } from "./assistant-providers";
  import AssistantConnectionMark from "./AssistantConnectionMark.svelte";

  interface Props {
    assignment: AssistantModelAssignmentView;
    providers: AssistantProviderView[];
    catalogs: Record<string, AssistantModelCatalogView | "loading">;
    loadCatalog: (providerId: string, refresh?: boolean) => void;
    /** Connection to start from instead of the saved one, such as after picking a billing mode. */
    initialProviderId?: string | null;
    onSave: (role: string, providerId: string | null, model: string | null, effort: string | null, maxOutputTokens: number | null) => Promise<string | null>;
    /** Closes the editor without saving. */
    onCancel?: () => void;
  }

  let { assignment, providers, catalogs, loadCatalog, initialProviderId = null, onSave, onCancel }: Props = $props();

  const DEFAULT = "";
  const uid = $props.id();

  // The form starts from the saved choice; edits stay local until saved.
  const saved = untrack(() => assignment);
  const seeded = untrack(() => initialProviderId);
  // With a single connection there is nothing to choose.
  const enabledAtStart = untrack(() => providers.filter((provider) => provider.enabled));
  const startProvider = seeded ?? saved.providerId ?? (enabledAtStart.length === 1 ? enabledAtStart[0].id : "");
  const reseeded = !!seeded && seeded !== saved.providerId;
  let providerId = $state(startProvider);
  let model = $state(reseeded ? "" : (saved.model ?? ""));
  let effort = $state(reseeded ? DEFAULT : (saved.reasoningEffort ?? DEFAULT));
  let maxTokens = $state(reseeded || saved.maxOutputTokens == null ? "" : String(saved.maxOutputTokens));
  let saving = $state(false);
  let error = $state<string | null>(null);
  // The table chose the connection; ask only when nothing chose one.
  const choosing = !startProvider || !enabledAtStart.some(item => item.id === startProvider);

  const enabledProviders = $derived(providers.filter((provider) => provider.enabled));
  const personal = $derived(enabledProviders.find(p => p.id === providerId)?.kind === ASSISTANT_PROVIDER_KIND.chatGpt);
  const needsMetadata = $derived(assignment.role === ASSISTANT_MODEL_ROLE.background && !!providerId &&
    !enabledProviders.find(item => item.id === providerId)?.egressCategories.includes(ASSISTANT_EGRESS_CATEGORY.metadata));
  const catalog = $derived(providerId ? catalogs[providerId] : undefined);
  const models = $derived(catalog && catalog !== "loading" ? catalog.models : []);
  const compatible = $derived(models.filter((item) => isCompatible(item, assignment.requiredCapabilities)));
  const chosen = $derived(models.find((item) => item.id === model));
  const efforts = $derived(chosen?.capabilitiesKnown === false && !chosen.reasoningEfforts.length
    ? [ASSISTANT_REASONING_EFFORT.low, ASSISTANT_REASONING_EFFORT.medium, ASSISTANT_REASONING_EFFORT.high] : (chosen?.reasoningEfforts ?? []));
  const requires = $derived(CAPABILITY_LABELS.filter(([code]) => assignment.requiredCapabilities.includes(code)).map(([, label]) => label));
  const dirty = $derived(
    providerId !== (assignment.providerId ?? (enabledAtStart.length === 1 ? enabledAtStart[0].id : "")) || model !== (assignment.model ?? "") ||
      effort !== (assignment.reasoningEffort ?? DEFAULT) || maxTokens !== (assignment.maxOutputTokens == null ? "" : String(assignment.maxOutputTokens)),
  );
  const roleLabel = $derived(ROLE_LABELS[assignment.role] ?? assignment.role);
  const connection = $derived(enabledProviders.find(item => item.id === providerId));
  const moving = $derived(!!providerId && providerId !== assignment.providerId);

  const pickerOptions = $derived(compatible.map(item => ({
    ...item, providerId, providerName: enabledProviders.find(provider => provider.id === providerId)?.name ?? "",
    model: item.id, isDefault: false, usesChatGptPlan: personal,
  })));

  $effect(() => {
    if (providerId && catalogs[providerId] === undefined) loadCatalog(providerId);
  });

  function chooseProvider(value: string) {
    if (!value || value === providerId) return;
    providerId = value;
    maxTokens = "";
    model = "";
    effort = DEFAULT;
  }

  function chooseModel(value: string) {
    model = value;
    if (effort && !models.find((item) => item.id === value)?.reasoningEfforts.includes(effort)) effort = DEFAULT;
  }

  async function save(clear = false) {
    saving = true;
    const tokens = maxTokens.trim() ? Number(maxTokens) : null;
    error = await onSave(assignment.role, clear ? null : providerId || null, clear ? null : model || null, clear ? null : effort || null, clear ? null : tokens);
    if (!error && clear) {
      providerId = "";
      model = "";
      effort = DEFAULT;
      maxTokens = "";
    }
    saving = false;
  }
</script>

<div class="flex flex-col gap-4 rounded-sm border border-border-subtle bg-surface-1 p-3 sm:p-4">
  {#if assignment.role === ASSISTANT_MODEL_ROLE.background}
    <p class="text-sm text-text-secondary">{needsMetadata ? "Edit this connection and allow “Titles and descriptions”, or choose another provider." : "Compares releases for approved series and checks plugin matches when library metadata monitoring is on. Provider charges may apply."}</p>
  {:else if assignment.role === ASSISTANT_MODEL_ROLE.vision}
    <p class="text-sm text-text-secondary">Checks artwork or helps identify videos in <a class="underline underline-offset-4" href="#metadata-monitor">metadata monitoring</a>. Allow “Titles and descriptions” plus “Artwork thumbnails” or “Video frames” for the checks you want.</p>
  {/if}

  {#if choosing}
  <div class="flex flex-col gap-1.5">
    <span id="{uid}-connection" class="text-label text-text-secondary">Connection</span>
    {#if enabledProviders.length}
      <ToggleGroup.Root type="single" variant="outline" spacing={2} aria-labelledby="{uid}-connection" class="flex flex-wrap justify-start"
        bind:value={() => providerId, chooseProvider}>
        {#each enabledProviders as provider (provider.id)}
          <ToggleGroup.Item value={provider.id} aria-label={`${provider.name}, ${BILLING_LABELS[billingOf(provider)]}`}
            class="h-auto min-h-control flex-col items-start gap-0 py-1.5 text-left data-[state=on]:border-border-accent data-[state=on]:bg-surface-3 data-[state=on]:shadow-[inset_3px_0_0_var(--color-text-secondary)]">
            <span class="text-control font-medium text-text-primary">{provider.name}</span>
            <span class="font-mono text-mono-sm text-text-muted">{BILLING_LABELS[billingOf(provider)]}</span>
          </ToggleGroup.Item>
        {/each}
      </ToggleGroup.Root>
    {:else}
      <p class="text-sm text-text-muted">Enable a connection first.</p>
    {/if}
  </div>

  {:else if connection}
    <div class="flex items-center gap-3">
      <AssistantConnectionMark provider={connection} size="sm" />
      <div class="min-w-0">
        <p class="truncate text-sm font-medium text-text-primary">{connection.name}</p>
        <p class="font-mono text-mono-sm text-text-muted">{BILLING_LABELS[billingOf(connection)]}{moving ? ` · ${roleLabel} moves here when you save` : ""}</p>
      </div>
    </div>
  {/if}

  <div class="flex flex-col gap-1.5">
    <span class="flex flex-wrap items-center gap-2 text-label text-text-secondary">
      Model
      {#each requires as label (label)}<Badge>{label}</Badge>{/each}
    </span>
    <div class="flex min-w-0 gap-2">
      <div class="min-w-0 flex-1">
        <AssistantModelMenu options={pickerOptions} selected={pickerOptions.find((item) => item.model === model) ?? null}
          placeholder={!providerId ? "Choose a connection" : catalog === "loading" ? "Loading…" : compatible.length ? "Choose" : "None available"}
          reasoning={false} disabled={!providerId || catalog === "loading"} onchoose={(option) => chooseModel(option.model)} />
      </div>
      <Button variant="ghost" size="icon" disabled={!providerId || catalog === "loading"} aria-label={`Reload ${roleLabel} models`}
        onclick={() => loadCatalog(providerId, true)}>
        <RefreshCw class={catalog === "loading" ? "size-4 animate-spin" : "size-4"} />
      </Button>
    </div>
    {#if catalog && catalog !== "loading" && catalog.error}
      <p class="text-mono-sm text-error-text" role="alert">{catalog.error}</p>
    {/if}
    {#if chosen?.description}
      <p class="text-mono-sm text-text-muted">{chosen.description}</p>
    {/if}
  </div>

  <div class="grid gap-3 sm:grid-cols-2">
    <div class="flex flex-col gap-1.5">
      <Label for="{uid}-effort">Reasoning effort</Label>
      <Select
        id="{uid}-effort"
        options={[{ value: DEFAULT, label: "Model default" }, ...efforts.map((code) => ({ value: code, label: EFFORT_LABELS[code] ?? code }))]}
        value={effort}
        disabled={!model || efforts.length === 0}
        ariaLabel={`${roleLabel} reasoning effort`}
        onchange={(value) => (effort = value)}
      />
    </div>
    {#if personal}
      <p class="self-end text-xs leading-relaxed text-text-secondary">ChatGPT manages reply length. This model is only available to you.</p>
    {:else}
      <TextField label="Longest reply (tokens)" type="number" value={maxTokens} placeholder="Default"
        onChange={(value) => (maxTokens = value)} />
    {/if}
  </div>

  {#if error}<p class="text-mono-sm text-error-text" role="alert">{error}</p>{/if}

  <div class="flex flex-wrap gap-2">
    <Button size="sm" disabled={saving || !dirty || !providerId || !model || needsMetadata} onclick={() => void save()}>{saving ? "Saving…" : moving && connection ? `Use ${connection.name}` : "Save"}</Button>
    {#if onCancel}<Button variant="ghost" size="sm" disabled={saving} onclick={onCancel}>Cancel</Button>{/if}
    {#if assignment.model}
      <Button variant="ghost" size="sm" class="ml-auto" disabled={saving} onclick={() => void save(true)}>Clear</Button>
    {/if}
  </div>
</div>
