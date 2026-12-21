<script lang="ts">
  import { Button, buttonVariants } from "@prismedia/ui-svelte";
  import { ASSISTANT_EGRESS_CATEGORY, ASSISTANT_MODEL_ROLE } from "$lib/api/generated/codes";
  import type { AssistantModelAssignmentView, AssistantProviderView } from "$lib/api/generated/model";
  import { ENTITY_KIND, resolveEntityHref } from "$lib/entities/entity-codes";
  import { upgradeTabId } from "$lib/assistant/upgrade-tab";
  import SettingsRow from "../SettingsRow.svelte";

  let { assignments, providers, seriesId, onSave }: {
    assignments: AssistantModelAssignmentView[];
    providers: AssistantProviderView[];
    seriesId: string | null;
    onSave: (role: string, providerId: string, model: string, effort: null, maxTokens: null) => Promise<string | null>;
  } = $props();

  const chat = $derived(assignments.find(item => item.role === ASSISTANT_MODEL_ROLE.chat));
  const upgrade = $derived(assignments.find(item => item.role === ASSISTANT_MODEL_ROLE.background));
  const configured = $derived(!!upgrade?.model);
  const selected = $derived(configured ? upgrade : chat);
  const provider = $derived(providers.find(item => item.id === selected?.providerId));
  const allowed = $derived(provider?.enabled && provider.allowAutomation !== false && provider.egressCategories.includes(ASSISTANT_EGRESS_CATEGORY.metadata));
  const returnId = $derived(seriesId && /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i.test(seriesId) ? seriesId : null);
  let saving = $state(false);
  let error = $state<string | null>(null);

  async function reuse() {
    if (!chat?.providerId || !chat.model || !allowed || configured || saving) return;
    saving = true;
    try {
      error = await onSave(ASSISTANT_MODEL_ROLE.background, chat.providerId, chat.model, null, null);
    } finally {
      saving = false;
    }
  }
</script>

{#if selected?.model && provider && upgrade}
  <SettingsRow label="Background model">
    {#snippet description()}
      {#if configured && allowed}
        <span role="status">Uses <strong class="break-all font-medium text-text-primary">{selected.model}</strong></span>
      {:else if !provider.enabled}
        Enable {provider.name} or choose another connection for background work.
      {:else if provider.allowAutomation === false}
        Open Sharing on {provider.name} to allow background work, or choose another connection.
      {:else if !allowed}
        To use {provider.name} for background work, edit its connection and allow “Titles and descriptions”.
      {:else}
        <span class="block">Use <strong class="break-all font-medium text-text-primary">{selected.model}</strong> for background work?</span>
        <span class="mt-1 block text-xs leading-relaxed">Approved plans can send your instructions and release details to {provider.name} in the background. Provider charges may apply. Enabled cleanup tasks can resume. Quality upgrades require a separate plan on each series.</span>
      {/if}
      {#if error}<span class="mt-1 block text-error-text" role="alert">{error}</span>{/if}
    {/snippet}
    {#if allowed && !configured}
      <Button size="sm" variant="secondary" disabled={saving} onclick={reuse}>{saving ? "Saving…" : "Use Chat model"}</Button>
    {:else if allowed && returnId}
      <a class={buttonVariants({ variant: "secondary", size: "sm" })} href={resolveEntityHref(ENTITY_KIND.videoSeries, returnId) + "?tab=" + upgradeTabId}>Review series</a>
    {:else if allowed}
      <a class={buttonVariants({ variant: "secondary", size: "sm" })} href="/series">Series upgrades</a>
    {/if}
  </SettingsRow>
{/if}
