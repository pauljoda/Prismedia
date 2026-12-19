<!--
  Model providers for the assistant. Any OpenAI-compatible server (local or hosted) or the
  Anthropic API can serve it; none is preferred. Each provider receives only the data
  categories ticked here, and there is never a silent fallback to another provider.
-->
<script lang="ts">
  import { onMount } from "svelte";
  import { Plus } from "@lucide/svelte";
  import { Badge, Button, Checkbox, Label, Panel, Select, StatusLed } from "@prismedia/ui-svelte";
  import {
    createAssistantProvider,
    deleteAssistantProvider,
    getAssistantStatus,
    listAssistantProviders,
    testAssistantProvider,
    updateAssistantProvider,
  } from "$lib/api/generated/prismedia";
  import type {
    AssistantProviderTestResult,
    AssistantProviderView,
    AssistantStatus,
    SaveAssistantProviderRequest,
  } from "$lib/api/generated/model";
  import { ASSISTANT_EGRESS_CATEGORY, ASSISTANT_PROVIDER_KIND } from "$lib/api/generated/codes";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { TextField } from "$lib/components/forms";
  import PasswordField from "$lib/components/forms/PasswordField.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";

  const KIND_OPTIONS = [
    { value: ASSISTANT_PROVIDER_KIND.openAiCompatible, label: "OpenAI-compatible", annotation: "Ollama, llama.cpp, LM Studio, vLLM, OpenRouter, OpenAI" },
    { value: ASSISTANT_PROVIDER_KIND.anthropic, label: "Anthropic" },
  ];
  const EGRESS_OPTIONS = [
    { value: ASSISTANT_EGRESS_CATEGORY.metadata, label: "Titles and descriptions", detail: "Required to answer questions" },
    { value: ASSISTANT_EGRESS_CATEGORY.transcriptExcerpts, label: "Dialogue excerpts", detail: "Short subtitle lines found by search" },
    { value: ASSISTANT_EGRESS_CATEGORY.frames, label: "Video frames", detail: "Not used yet" },
    { value: ASSISTANT_EGRESS_CATEGORY.audio, label: "Audio clips", detail: "Not used yet" },
  ];

  type Draft = SaveAssistantProviderRequest & { id: string | null };

  let providers = $state<AssistantProviderView[]>([]);
  let status = $state<AssistantStatus | null>(null);
  let loading = $state(true);
  let error = $state<string | null>(null);
  let draft = $state<Draft | null>(null);
  let saving = $state(false);
  let tests = $state<Record<string, AssistantProviderTestResult | "running">>({});
  let deleting = $state<AssistantProviderView | null>(null);

  onMount(() => void refresh());

  async function refresh() {
    loading = true;
    try {
      providers = unwrapGenerated<AssistantProviderView[]>(await listAssistantProviders(), "Couldn’t load providers.");
      status = unwrapGenerated<AssistantStatus>(await getAssistantStatus(), "Couldn’t read assistant status.");
      error = null;
    } catch (err) {
      error = err instanceof Error ? err.message : "Couldn’t load providers.";
    } finally {
      loading = false;
    }
  }

  function edit(provider: AssistantProviderView | null) {
    draft = provider
      ? {
          id: provider.id, name: provider.name, kind: provider.kind, endpoint: provider.endpoint, model: provider.model,
          visionModel: provider.visionModel, apiKey: null, clearApiKey: false, enabled: provider.enabled,
          isDefault: provider.isDefault, egressCategories: [...provider.egressCategories],
        }
      : {
          id: null, name: "", kind: ASSISTANT_PROVIDER_KIND.openAiCompatible, endpoint: "", model: "", visionModel: null,
          apiKey: null, clearApiKey: false, enabled: true, isDefault: providers.length === 0,
          egressCategories: [ASSISTANT_EGRESS_CATEGORY.metadata, ASSISTANT_EGRESS_CATEGORY.transcriptExcerpts],
        };
  }

  function toggleEgress(value: string, checked: boolean) {
    if (!draft) return;
    draft.egressCategories = checked
      ? [...new Set([...draft.egressCategories, value])]
      : draft.egressCategories.filter((item) => item !== value);
  }

  async function save() {
    if (!draft) return;
    saving = true;
    try {
      const { id, ...request } = draft;
      const body = { ...request, endpoint: request.endpoint?.trim() || null, apiKey: request.apiKey?.trim() || null };
      unwrapGenerated(id ? await updateAssistantProvider(id, body) : await createAssistantProvider(body), "Couldn’t save the provider.");
      draft = null;
      error = null;
      await refresh();
    } catch (err) {
      error = err instanceof Error ? err.message : "Couldn’t save the provider.";
    } finally {
      saving = false;
    }
  }

  async function test(provider: AssistantProviderView) {
    tests = { ...tests, [provider.id]: "running" };
    try {
      const result = unwrapGenerated<AssistantProviderTestResult>(await testAssistantProvider(provider.id), "Test failed.");
      tests = { ...tests, [provider.id]: result };
    } catch (err) {
      tests = { ...tests, [provider.id]: { ok: false, message: err instanceof Error ? err.message : "Test failed.", elapsedMilliseconds: 0 } };
    }
  }

  async function confirmDelete() {
    if (!deleting) return;
    await deleteAssistantProvider(deleting.id);
    deleting = null;
    await refresh();
  }

  function kindLabel(kind: string) {
    return KIND_OPTIONS.find((option) => option.value === kind)?.label ?? kind;
  }
</script>

<div class="flex flex-col gap-4">
  {#if error}
    <p class="text-sm text-error-text" role="alert">{error}</p>
  {/if}

  <Panel class="p-4">
    <div class="flex flex-wrap items-center gap-x-6 gap-y-2 text-sm">
      <span class="flex items-center gap-2">
        <StatusLed status={status?.modelConfigured ? "active" : "idle"} />
        {status?.modelConfigured ? `${status.providerName} · ${status.model}` : "No model: dialogue search only"}
      </span>
      <span class="font-mono text-mono-sm text-text-muted">{status ? `${status.indexedSubtitleTracks} subtitle tracks searchable` : ""}</span>
    </div>
  </Panel>

  {#if !loading}
    <div class="flex flex-col gap-2">
      {#each providers as provider (provider.id)}
        {@const result = tests[provider.id]}
        <Panel class="flex flex-col gap-3 p-4">
          <div class="flex flex-wrap items-start gap-3">
            <div class="min-w-0 flex-1">
              <p class="flex items-center gap-2 font-heading text-sm font-semibold text-text-primary">
                {provider.name}
                {#if provider.isDefault}<Badge variant="accent">Default</Badge>{/if}
                {#if !provider.enabled}<Badge>Off</Badge>{/if}
              </p>
              <p class="truncate font-mono text-mono-sm text-text-muted">
                {kindLabel(provider.kind)} · {provider.model}{provider.endpoint ? ` · ${provider.endpoint}` : ""}
              </p>
              <p class="mt-1 text-mono-sm text-text-muted">
                Shares: {provider.egressCategories.length
                  ? EGRESS_OPTIONS.filter((option) => provider.egressCategories.includes(option.value)).map((option) => option.label).join(", ")
                  : "nothing"}
              </p>
            </div>
            <div class="flex gap-2">
              <Button variant="outline" size="sm" disabled={result === "running" || !provider.enabled} onclick={() => void test(provider)}>Test</Button>
              <Button variant="outline" size="sm" onclick={() => edit(provider)}>Edit</Button>
              <Button variant="ghost" size="sm" onclick={() => (deleting = provider)}>Remove</Button>
            </div>
          </div>
          {#if result && result !== "running"}
            <p class="flex items-center gap-2 text-mono-sm {result.ok ? 'text-text-secondary' : 'text-error-text'}" role="status">
              <StatusLed status={result.ok ? "active" : "error"} />
              {result.ok ? `Responded in ${result.elapsedMilliseconds} ms` : result.message}
            </p>
          {/if}
        </Panel>
      {/each}
    </div>

    {#if !draft}
      <div><Button variant="outline" size="sm" onclick={() => edit(null)}><Plus class="size-4" />Add provider</Button></div>
    {/if}
  {/if}

  {#if draft}
    <Panel class="flex flex-col gap-4 p-4">
      <h3 class="font-heading text-sm font-semibold text-text-primary">{draft.id ? "Edit provider" : "Add provider"}</h3>
      <div class="grid gap-4 md:grid-cols-2">
        <TextField label="Name" value={draft.name} onChange={(value) => draft && (draft.name = value)} required />
        <div class="flex flex-col gap-1.5">
          <Label>Type</Label>
          <Select options={KIND_OPTIONS} value={draft.kind} ariaLabel="Provider type" onchange={(value) => draft && (draft.kind = value)} />
        </div>
        <TextField label="Endpoint" type="url" value={draft.endpoint ?? ""} onChange={(value) => draft && (draft.endpoint = value)}
          placeholder={draft.kind === ASSISTANT_PROVIDER_KIND.anthropic ? "Default Anthropic endpoint" : "http://localhost:11434/v1"}
          helper={draft.kind === ASSISTANT_PROVIDER_KIND.anthropic ? "Optional" : "Base URL of the OpenAI-compatible API"} />
        <TextField label="Model" value={draft.model} onChange={(value) => draft && (draft.model = value)} required />
        <PasswordField label="API key" value={draft.apiKey ?? ""} onChange={(value) => draft && (draft.apiKey = value)}
          autocomplete="off"
          helper={draft.id && providers.find((item) => item.id === draft?.id)?.hasApiKey ? "Saved. Leave blank to keep it." : "Optional for local servers"} />
      </div>

      <fieldset class="flex flex-col gap-2">
        <legend class="mb-1 text-label text-text-secondary">Data this provider may receive</legend>
        {#each EGRESS_OPTIONS as option (option.value)}
          <label class="flex items-start gap-2.5 text-sm">
            <Checkbox class="mt-0.5" checked={draft.egressCategories.includes(option.value)} onchange={(checked) => toggleEgress(option.value, checked)} />
            <span><span class="text-text-primary">{option.label}</span> <span class="text-text-muted">· {option.detail}</span></span>
          </label>
        {/each}
      </fieldset>

      <div class="flex flex-wrap gap-5 text-sm">
        <label class="flex items-center gap-2.5"><Checkbox checked={draft.enabled} onchange={(checked) => draft && (draft.enabled = checked)} />Enabled</label>
        <label class="flex items-center gap-2.5"><Checkbox checked={draft.isDefault} onchange={(checked) => draft && (draft.isDefault = checked)} />Default provider</label>
      </div>

      <div class="flex gap-2">
        <Button size="sm" disabled={saving || !draft.name.trim() || !draft.model.trim()} onclick={() => void save()}>Save</Button>
        <Button variant="ghost" size="sm" onclick={() => (draft = null)}>Cancel</Button>
      </div>
    </Panel>
  {/if}
</div>

{#if deleting}
  <ConfirmDialog
    open
    title="Remove provider"
    message={`Remove ${deleting.name} and its saved key? Past conversations are kept.`}
    confirmLabel="Remove"
    danger
    onConfirm={confirmDelete}
    onClose={() => (deleting = null)}
  />
{/if}
