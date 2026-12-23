<!--
  The models people can switch between in chat. The Chat model is always offered and is the
  default; extra models must be able to call tools. Changes save immediately.
-->
<script lang="ts">
  import { untrack } from "svelte";
  import { Plus, X } from "@lucide/svelte";
  import AssistantModelMenu from "$lib/components/assistant/AssistantModelMenu.svelte";
  import { Badge, Button, Select } from "@prismedia/ui-svelte";
  import { listAssistantChatModels, saveAssistantChatModels } from "$lib/api/generated/prismedia";
  import type { AssistantChatModelOption, AssistantChatModelsView, AssistantModelCatalogView, AssistantProviderView } from "$lib/api/generated/model";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { formatTokens, formatUsd, isCompatible } from "./assistant-models";

  interface Props {
    providers: AssistantProviderView[];
    catalogs: Record<string, AssistantModelCatalogView | "loading">;
    loadCatalog: (providerId: string, refresh?: boolean) => void;
    /** Capabilities a chat model needs. */
    required: readonly string[];
    /** Changes whenever the Chat model assignment is saved, so the default is re-read. */
    revision: unknown;
    /** Number of extra models in the menu, for the row summary. */
    count?: number;
    /** Extra models in the menu, for the row summary's marks. */
    entries?: AssistantChatModelOption[];
    /** Reload any open chat picker only after the server accepts the menu change. */
    onSaved: () => void;
  }

  let { providers, catalogs, loadCatalog, required, revision, onSaved, count = $bindable(0), entries = $bindable([]) }: Props = $props();

  const MAX_OPTIONS = 12;
  let view = $state<AssistantChatModelsView | null>(null);
  let providerId = $state(untrack(() => providers.find((provider) => provider.enabled)?.id ?? ""));
  let model = $state("");
  let saving = $state(false);
  let error = $state<string | null>(null);

  const enabledProviders = $derived(providers.filter((provider) => provider.enabled));
  const chatDefault = $derived(view?.options.find(option => option.isDefault));
  const options = $derived(view?.options.filter(option => !option.usesChatGptPlan) ?? []);
  const catalog = $derived(providerId ? catalogs[providerId] : undefined);
  const available = $derived(
    catalog && catalog !== "loading"
      ? catalog.models.filter((item) => isCompatible(item, required) &&
        !options.some((option) => option.providerId === providerId && option.model === item.id))
      : [],
  );

  const pickerOptions = $derived(available.map(item => ({
    ...item, providerId, providerName: enabledProviders.find(provider => provider.id === providerId)?.name ?? "",
    model: item.id, isDefault: false,
  })));

  $effect(() => {
    if (!enabledProviders.some(item => item.id === providerId)) {
      providerId = enabledProviders[0]?.id ?? "";
      model = "";
    }
    if (providerId && catalogs[providerId] === undefined) loadCatalog(providerId);
  });

  $effect(() => {
    void revision;
    untrack(() => void load());
  });

  async function load() {
    try {
      view = unwrapGenerated<AssistantChatModelsView>(await listAssistantChatModels(), "Couldn’t load the chat menu.");
    } catch (err) {
      error = err instanceof Error ? err.message : "Couldn’t load the chat menu.";
    }
  }

  async function save(next: AssistantChatModelOption[] | { providerId: string; model: string }[]) {
    saving = true;
    try {
      view = unwrapGenerated<AssistantChatModelsView>(
        await saveAssistantChatModels({ models: next.map(({ providerId, model }) => ({ providerId, model })) }),
        "Couldn’t save the chat menu.",
      );
      error = null;
      model = "";
      onSaved();
    } catch (err) {
      error = err instanceof Error ? err.message : "Couldn’t save the chat menu.";
    }
    saving = false;
  }

  const extras = $derived(options.filter((option) => !option.isDefault));
  $effect(() => { count = extras.length; entries = extras; });

  function details(option: AssistantChatModelOption) {
    return [option.providerName, option.contextLength ? formatTokens(Number(option.contextLength)) : null, price(option)]
      .filter(Boolean).join(" · ");
  }

  function price(option: AssistantChatModelOption) {
    if (option.promptPricePerMillion == null || option.completionPricePerMillion == null) return null;
    return `${formatUsd(Number(option.promptPricePerMillion))} / ${formatUsd(Number(option.completionPricePerMillion))}`;
  }
</script>

<div class="flex flex-col gap-3 rounded-sm border border-border-subtle bg-surface-1 p-3 sm:p-4">

  {#if chatDefault?.usesChatGptPlan}
    <p class="text-sm text-text-secondary">Your ChatGPT plan is private. Other users can choose the API models you add here.</p>
  {/if}
  {#if options.length}
    <ul class="flex flex-col divide-y divide-border-subtle" aria-label="Chat menu models">
      {#each options as option (`${option.providerId}|${option.model}`)}
        <li class="flex min-w-0 items-center gap-3 py-2">
          <div class="min-w-0 flex-1">
            <div class="flex min-w-0 items-center gap-2">
              <span class="truncate text-sm text-text-primary">{option.name}</span>
              {#if option.isDefault}<Badge>Default</Badge>{/if}
            </div>
            <span class="block truncate tabular-nums text-mono-sm text-text-muted">{details(option)}</span>
          </div>
          {#if !option.isDefault}
            <Button variant="ghost" size="icon-sm" aria-label={`Remove ${option.name}`} disabled={saving}
              onclick={() => void save(extras.filter((item) => item !== option))}>
              <X class="size-4" />
            </Button>
          {/if}
        </li>
      {/each}
    </ul>
  {:else if view && !chatDefault}
    <p class="text-mono-sm text-text-muted">Choose a Chat model first.</p>
  {/if}

  {#if chatDefault && extras.length < MAX_OPTIONS}
    <div class="grid gap-2 border-t border-border-subtle pt-3 md:grid-cols-[minmax(0,14rem)_minmax(0,1fr)_auto]">
      <Select
        options={enabledProviders.map((provider) => ({ value: provider.id, label: provider.name }))}
        value={providerId}
        placeholder="Connection"
        ariaLabel="Chat menu connection"
        onchange={(value) => { providerId = value; model = ""; }}
      />
      <AssistantModelMenu options={pickerOptions} selected={pickerOptions.find((item) => item.model === model) ?? null}
        placeholder={!providerId ? "Choose a provider" : catalog === "loading" ? "Loading…" : available.length ? "Add a model" : "None available"}
        reasoning={false} disabled={!providerId || catalog === "loading"} onchoose={(option) => (model = option.model)} />
      <Button size="sm" disabled={saving || !model} onclick={() => void save([...extras, { providerId, model }])}>
        <Plus class="size-4" />Add
      </Button>
    </div>
  {/if}

  {#if error}<p class="text-mono-sm text-error-text" role="alert">{error}</p>{/if}
  <p class="tabular-nums text-mono-sm text-text-muted">{extras.length} / {MAX_OPTIONS} extra models</p>
</div>
