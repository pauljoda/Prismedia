<!--
  Adds or edits a provider connection: where it is, its key, and what it may receive. Models are
  chosen per kind of work, not here.
-->
<script lang="ts">
  import { Button, Checkbox, Label, Select } from "@prismedia/ui-svelte";
  import type { AssistantProviderView, SaveAssistantProviderRequest } from "$lib/api/generated/model";
  import { ASSISTANT_EGRESS_CATEGORY, ASSISTANT_PROVIDER_KIND } from "$lib/api/generated/codes";
  import { TextField } from "$lib/components/forms";
  import PasswordField from "$lib/components/forms/PasswordField.svelte";
  import { EGRESS_OPTIONS, KIND_OPTIONS } from "./assistant-providers";

  interface Props {
    provider: AssistantProviderView | null;
    saving: boolean;
    onSave: (id: string | null, request: SaveAssistantProviderRequest) => void;
    onCancel: () => void;
  }

  let { provider, saving, onSave, onCancel }: Props = $props();

  const initial = (): SaveAssistantProviderRequest => provider
    ? {
        name: provider.name, kind: provider.kind, endpoint: provider.endpoint, apiKey: null, clearApiKey: false,
        enabled: provider.enabled, egressCategories: [...provider.egressCategories],
      }
    : {
        name: "", kind: ASSISTANT_PROVIDER_KIND.openAiCompatible, endpoint: "", apiKey: null, clearApiKey: false, enabled: true,
        egressCategories: [ASSISTANT_EGRESS_CATEGORY.metadata, ASSISTANT_EGRESS_CATEGORY.transcriptExcerpts],
      };
  let draft = $state(initial());

  const needsEndpoint = $derived(draft.kind === ASSISTANT_PROVIDER_KIND.openAiCompatible);
  const showsEndpoint = $derived(draft.kind !== ASSISTANT_PROVIDER_KIND.openRouter);

  function toggleEgress(value: string, checked: boolean) {
    draft.egressCategories = checked
      ? [...new Set([...draft.egressCategories, value])]
      : draft.egressCategories.filter((item) => item !== value);
  }

  function submit() {
    onSave(provider?.id ?? null, {
      ...draft,
      endpoint: showsEndpoint ? draft.endpoint?.trim() || null : null,
      apiKey: draft.apiKey?.trim() || null,
    });
  }
</script>

<form class="flex flex-col gap-4 rounded-sm border border-border-subtle bg-surface-1 p-3 sm:p-4" aria-label={provider ? `Edit ${provider.name}` : "Add connection"}
  onsubmit={(event) => { event.preventDefault(); if (!saving && draft.name.trim() && !(needsEndpoint && !draft.endpoint?.trim())) submit(); }}>
  {#if !provider}<p class="font-heading text-sm font-medium text-text-primary">Other provider</p>{/if}
  <div class="grid gap-4 md:grid-cols-2">
    <TextField label="Name" value={draft.name} onChange={(value) => (draft.name = value)} required />
    <div class="flex flex-col gap-1.5">
      <Label>Type</Label>
      <Select options={KIND_OPTIONS} value={draft.kind} ariaLabel="Provider type" onchange={(value) => (draft.kind = value)} />
    </div>
    {#if showsEndpoint}
      <TextField label="Endpoint" type="url" value={draft.endpoint ?? ""} onChange={(value) => (draft.endpoint = value)}
        placeholder={needsEndpoint ? "http://localhost:11434/v1" : "Default Anthropic endpoint"}
        helper={needsEndpoint ? "Base URL of the OpenAI-compatible API" : "Optional"} />
    {/if}
    <PasswordField label="API key" value={draft.apiKey ?? ""} onChange={(value) => (draft.apiKey = value)} autocomplete="off"
      helper={provider?.hasApiKey ? "Saved. Leave blank to keep it." : needsEndpoint ? "Optional for local servers" : undefined} />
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

  <label class="flex items-center gap-2.5 text-sm"><Checkbox checked={draft.enabled} onchange={(checked) => (draft.enabled = checked)} />Enabled</label>

  <div class="flex gap-2">
    <Button type="submit" size="sm" disabled={saving || !draft.name.trim() || (needsEndpoint && !draft.endpoint?.trim())}>{saving ? "Saving…" : "Save"}</Button>
    <Button type="button" variant="ghost" size="sm" onclick={onCancel}>Cancel</Button>
  </div>
</form>
