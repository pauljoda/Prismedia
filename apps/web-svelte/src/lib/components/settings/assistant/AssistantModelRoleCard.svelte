<!--
  The model for one kind of work. Only providers' models that can do the work are offered; the
  reasoning effort list comes from the chosen model.
-->
<script lang="ts">
  import { untrack } from "svelte";
  import { RefreshCw } from "@lucide/svelte";
  import AssistantModelMenu from "$lib/components/assistant/AssistantModelMenu.svelte";
  import { Badge, Button, Label, Panel, Select } from "@prismedia/ui-svelte";
  import type { AssistantModelAssignmentView, AssistantModelCatalogView, AssistantProviderView } from "$lib/api/generated/model";
  import { ASSISTANT_EGRESS_CATEGORY, ASSISTANT_MODEL_ROLE, ASSISTANT_PROVIDER_KIND, ASSISTANT_REASONING_EFFORT } from "$lib/api/generated/codes";
  import { TextField } from "$lib/components/forms";
  import { CAPABILITY_LABELS, EFFORT_LABELS, ROLE_LABELS, isCompatible } from "./assistant-models";

  interface Props {
    assignment: AssistantModelAssignmentView;
    providers: AssistantProviderView[];
    catalogs: Record<string, AssistantModelCatalogView | "loading">;
    loadCatalog: (providerId: string, refresh?: boolean) => void;
    onSave: (role: string, providerId: string | null, model: string | null, effort: string | null, maxOutputTokens: number | null) => Promise<string | null>;
  }

  let { assignment, providers, catalogs, loadCatalog, onSave }: Props = $props();

  const DEFAULT = "";

  // The form starts from the saved choice; edits stay local until saved.
  const saved = untrack(() => assignment);
  // With a single connection there is nothing to choose.
  const enabledAtStart = untrack(() => providers.filter((provider) => provider.enabled));
  let providerId = $state(saved.providerId ?? (enabledAtStart.length === 1 ? enabledAtStart[0].id : ""));
  let model = $state(saved.model ?? "");
  let effort = $state(saved.reasoningEffort ?? DEFAULT);
  let maxTokens = $state(saved.maxOutputTokens == null ? "" : String(saved.maxOutputTokens));
  let saving = $state(false);
  let error = $state<string | null>(null);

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
  const fallbackLabel = $derived(assignment.fallbackRole ? ROLE_LABELS[assignment.fallbackRole] : null);

  const pickerOptions = $derived(compatible.map(item => ({
    ...item, providerId, providerName: enabledProviders.find(provider => provider.id === providerId)?.name ?? "",
    model: item.id, isDefault: false, usesChatGptPlan: personal,
  })));

  $effect(() => {
    if (providerId && catalogs[providerId] === undefined) loadCatalog(providerId);
  });

  function chooseProvider(value: string) {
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

<Panel class="flex flex-col gap-3 p-4">
  <div class="flex flex-wrap items-center gap-2">
    <h4 class="font-heading text-sm font-semibold text-text-primary">{ROLE_LABELS[assignment.role] ?? assignment.role}</h4>
    {#each requires as label (label)}<Badge>{label}</Badge>{/each}
    {#if !assignment.model && fallbackLabel}<span class="text-mono-sm text-text-muted">Uses {fallbackLabel}</span>{/if}
  </div>

  {#if assignment.role === ASSISTANT_MODEL_ROLE.background}
    <p class="text-sm text-text-secondary">{needsMetadata ? "Edit this connection and allow “Titles and descriptions”, or choose another provider." : "Compares releases for approved series and checks plugin matches when library metadata monitoring is on. Provider charges may apply."}</p>
  {:else if assignment.role === ASSISTANT_MODEL_ROLE.vision}
    <p class="text-sm text-text-secondary">Checks artwork or helps identify videos in <a class="underline underline-offset-4" href="#metadata-monitor">metadata monitoring</a>. Allow “Titles and descriptions” plus “Artwork thumbnails” or “Video frames” for the checks you want.</p>
  {/if}

  <div class="grid gap-3 md:grid-cols-[minmax(0,14rem)_minmax(0,1fr)]">
    <Select
      options={enabledProviders.map((provider) => ({ value: provider.id, label: provider.name }))}
      value={providerId}
      placeholder="Provider"
      ariaLabel={`${ROLE_LABELS[assignment.role]} provider`}
      onchange={chooseProvider}
    />
    <div class="flex min-w-0 gap-2">
      <div class="min-w-0 flex-1">
        <AssistantModelMenu options={pickerOptions} selected={pickerOptions.find((item) => item.model === model) ?? null}
          placeholder={!providerId ? "Choose a provider" : catalog === "loading" ? "Loading…" : compatible.length ? "Choose" : "None available"}
          reasoning={false} disabled={!providerId || catalog === "loading"} onchoose={(option) => chooseModel(option.model)} />
      </div>
      <Button variant="ghost" size="sm" disabled={!providerId || catalog === "loading"} aria-label="Reload models"
        onclick={() => loadCatalog(providerId, true)}>
        <RefreshCw class="size-4" />
      </Button>
    </div>
  </div>

  {#if catalog && catalog !== "loading" && catalog.error}
    <p class="text-mono-sm text-error-text" role="alert">{catalog.error}</p>
  {/if}
  {#if chosen?.description}
    <p class="text-mono-sm text-text-muted">{chosen.description}</p>
  {/if}

  <div class="grid gap-3 md:grid-cols-2">
    <div class="flex flex-col gap-1.5">
      <Label>Reasoning effort</Label>
      <Select
        options={[{ value: DEFAULT, label: "Model default" }, ...efforts.map((code) => ({ value: code, label: EFFORT_LABELS[code] ?? code }))]}
        value={effort}
        disabled={!model || efforts.length === 0}
        ariaLabel="Reasoning effort"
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

  <div class="flex gap-2">
    <Button size="sm" disabled={saving || !dirty || !providerId || !model || needsMetadata} onclick={() => void save()}>Save</Button>
    {#if assignment.model}
      <Button variant="ghost" size="sm" disabled={saving} onclick={() => void save(true)}>Clear</Button>
    {/if}
  </div>
</Panel>
