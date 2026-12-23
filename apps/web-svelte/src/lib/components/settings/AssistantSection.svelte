<!--
  Assistant connections, models and automation as inline settings rows. A connection is any provider: OpenRouter by sign-in, any
  OpenAI-compatible server (local or hosted) or the Anthropic API; none is preferred. Each kind of
  work then gets its own model, chosen only from models able to do it. Each connection receives
  only the data categories ticked for it, and there is never a silent fallback to another provider.
-->
<script lang="ts">
  import { onMount } from "svelte";
  import { useSession } from "$lib/stores/session.svelte";
  const session = useSession();
  import { page } from "$app/state";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import { goto } from "$app/navigation";
  import { AlertTriangle, Bot, ExternalLink, Plus, Server } from "@lucide/svelte";
  import { Alert, Badge, Button, Panel, StatusLed, Toggle, buttonVariants } from "@prismedia/ui-svelte";
  import {
    completeOpenRouterConnection,
    createAssistantProvider,
    deleteAssistantProvider,
    getAssistantProviderAccount,
    getAssistantStatus,
    listAssistantModelAssignments,
    listAssistantProviderModels,
    listAssistantProviders,
    saveAssistantModelAssignment,
    startOpenRouterConnection,
    testAssistantProvider,
    updateAssistantProvider,
  } from "$lib/api/generated/prismedia";
  import type {
    AssistantChatModelOption,
    AssistantModelAssignmentView,
    AssistantModelCatalogView,
    AssistantProviderAccountView,
    AssistantProviderTestResult,
    AssistantProviderView,
    AssistantStatus,
    OpenRouterConnectionStart,
    SaveAssistantProviderRequest,
  } from "$lib/api/generated/model";
  import { ASSISTANT_EGRESS_CATEGORY, ASSISTANT_MODEL_ROLE, ASSISTANT_PROVIDER_KIND } from "$lib/api/generated/codes";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { TextField } from "$lib/components/forms";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import ChatGptConnections from "./assistant/ChatGptConnections.svelte";
  import AssistantChatMenuCard from "./assistant/AssistantChatMenuCard.svelte";
  import ContentFinder from "../assistant/ContentFinder.svelte";
  import MetadataMonitor from "../assistant/MetadataMonitor.svelte";
  import UpgradeModelSetup from "./assistant/UpgradeModelSetup.svelte";
  import AssistantUsage from "./assistant/AssistantUsage.svelte";
  import AssistantRoutingTable from "./assistant/AssistantRoutingTable.svelte";
  import AssistantConnectionMark from "./assistant/AssistantConnectionMark.svelte";
  import AssistantLabMark from "$lib/components/assistant/AssistantLabMark.svelte";
  import SettingsRow from "./SettingsRow.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import AssistantProviderForm from "./assistant/AssistantProviderForm.svelte";
  import { ROLE_LABELS, formatUsd, modelLab } from "./assistant/assistant-models";
  import { BILLING_LABELS, EGRESS_OPTIONS, billingOf, kindLabel, openRouterCallback } from "./assistant/assistant-providers";

  /** What the provider form is editing: a provider, a new one, or nothing. */
  type Editing = { provider: AssistantProviderView | null } | null;
  /** An OpenRouter sign-in waiting for its code. */
  type PendingSignIn = { start: OpenRouterConnectionStart; providerId: string | null; code: string };

  let providers = $state<AssistantProviderView[]>([]);
  let assignments = $state<AssistantModelAssignmentView[]>([]);
  const shared = $derived(providers.filter(p => p.kind !== ASSISTANT_PROVIDER_KIND.chatGpt));
  const vision = $derived(assignments.find(item => item.role === ASSISTANT_MODEL_ROLE.vision));
  const visionProvider = $derived(providers.find(item => item.enabled && item.allowAutomation !== false && item.id === vision?.providerId));
  const frameLabel = $derived(vision?.model && visionProvider
    && visionProvider.egressCategories.includes(ASSISTANT_EGRESS_CATEGORY.frames)
    && visionProvider.egressCategories.includes(ASSISTANT_EGRESS_CATEGORY.metadata)
    ? visionProvider.name + " · " + vision.model : null);
  const visionLabel = $derived(vision?.model && visionProvider
    && visionProvider.egressCategories.includes(ASSISTANT_EGRESS_CATEGORY.artwork)
    && visionProvider.egressCategories.includes(ASSISTANT_EGRESS_CATEGORY.metadata)
    ? visionProvider.name + " · " + vision.model : null);
  let status = $state<AssistantStatus | null>(null);
  let accounts = $state<Record<string, AssistantProviderAccountView | null>>({});
  let catalogs = $state<Record<string, AssistantModelCatalogView | "loading">>({});
  let loading = $state(true);
  let error = $state<string | null>(null);
  let editing = $state<Editing>(null);
  let saving = $state(false);
  let tests = $state<Record<string, AssistantProviderTestResult | "running">>({});
  let deleting = $state<AssistantProviderView | null>(null);
  let signIn = $state<PendingSignIn | null>(null);
  let connecting = $state(false);
  let toggling = $state<string | null>(null);
  let chatGpt = $state<ReturnType<typeof ChatGptConnections> | null>(null);
  let chatGptOpen = $state(false);
  let chatMenuCount = $state(0);
  let chatMenuOpen = $state(false);
  let chatMenuEntries = $state<AssistantChatModelOption[]>([]);
  const chatAssignment = $derived(assignments.find(item => item.role === ASSISTANT_MODEL_ROLE.chat));
  /** Column detail for the routing table: plan accounts by name, API connections by balance. */
  const columnNotes = $derived(Object.fromEntries(providers.flatMap(provider => {
    const account = accounts[provider.id];
    return account?.remainingUsd != null ? [[provider.id, `${new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" }).format(Number(account.remainingUsd))} left`]] : [];
  })));

  // The side panel, when this layout provides one, shows the Chat default and its billing badge.
  const assistant = (() => { try { return useAssistantSession(); } catch { return null; } })();

  /** Refreshes the open side panel's model list and status after a default or connection changes. */
  function syncPanel() {
    if (!assistant?.open) return;
    void assistant.refreshModels();
    void assistant.refreshStatus();
  }

  /** Which kinds of work each connection currently serves, such as "Chat, Vision". */
  const usage = $derived(Object.fromEntries(providers.map(provider => [provider.id,
    assignments.filter(item => item.model && item.providerId === provider.id).map(item => ROLE_LABELS[item.role] ?? item.role).join(", ")])));
  const adding = $derived(chatGptOpen || !!editing || !!signIn);

  onMount(() => {
    const code = page.url.searchParams.get("code");
    const state = page.url.searchParams.get("state");
    if (code && state) {
      void goto(page.url.pathname, { replaceState: true });
      void finishSignIn(state, code, sessionStorage.getItem(SIGN_IN_PROVIDER_KEY));
      sessionStorage.removeItem(SIGN_IN_PROVIDER_KEY);
    } else {
      void refresh();
    }
  });

  /** Remembers which connection a redirecting sign-in renews. */
  const SIGN_IN_PROVIDER_KEY = "prismedia.assistant.openrouter-provider";

  async function refresh(keepOpen = false) {
    if (!keepOpen) loading = true;
    catalogs = {};
    try {
      providers = unwrapGenerated<AssistantProviderView[]>(await listAssistantProviders(), "Couldn’t load connections.");
      assignments = unwrapGenerated<AssistantModelAssignmentView[]>(await listAssistantModelAssignments(), "Couldn’t load models.");
      void session.refreshAi();
      status = unwrapGenerated<AssistantStatus>(await getAssistantStatus(), "Couldn’t read assistant status.");
      error = null;
      void loadAccounts();
      syncPanel();
    } catch (err) {
      error = err instanceof Error ? err.message : "Couldn’t load connections.";
    } finally {
      loading = false;
    }
  }

  async function loadAccounts() {
    for (const provider of providers.filter((item) => item.kind === ASSISTANT_PROVIDER_KIND.openRouter && item.hasApiKey)) {
      const response = await getAssistantProviderAccount(provider.id);
      accounts = { ...accounts, [provider.id]: response.status === 200 ? (response.data as AssistantProviderAccountView) : null };
    }
  }

  async function loadCatalog(providerId: string, refresh = false) {
    catalogs = { ...catalogs, [providerId]: "loading" };
    try {
      const view = unwrapGenerated<AssistantModelCatalogView>(await listAssistantProviderModels(providerId, { refresh }), "Couldn’t load models.");
      catalogs = { ...catalogs, [providerId]: view };
    } catch (err) {
      catalogs = { ...catalogs, [providerId]: { providerId, models: [], error: err instanceof Error ? err.message : "Couldn’t load models." } };
    }
  }

  async function connectOpenRouter(providerId: string | null) {
    connecting = true;
    try {
      const callbackUrl = openRouterCallback(window.location);
      const start = unwrapGenerated<OpenRouterConnectionStart>(await startOpenRouterConnection({ callbackUrl }), "Couldn’t start the sign-in.");
      if (callbackUrl) {
        if (providerId) sessionStorage.setItem(SIGN_IN_PROVIDER_KEY, providerId);
        else sessionStorage.removeItem(SIGN_IN_PROVIDER_KEY);
        window.location.assign(start.authorizationUrl);
        return;
      }
      window.open(start.authorizationUrl, "_blank", "noopener");
      signIn = { start, providerId, code: "" };
    } catch (err) {
      error = err instanceof Error ? err.message : "Couldn’t start the sign-in.";
    } finally {
      connecting = false;
    }
  }

  async function finishSignIn(state: string, code: string, providerId: string | null) {
    connecting = true;
    try {
      unwrapGenerated(await completeOpenRouterConnection({ state, code: code.trim(), providerId }), "Couldn’t connect OpenRouter.");
      signIn = null;
      error = null;
    } catch (err) {
      error = err instanceof Error ? err.message : "Couldn’t connect OpenRouter.";
    } finally {
      connecting = false;
      await refresh();
    }
  }

  async function saveProvider(id: string | null, request: SaveAssistantProviderRequest) {
    saving = true;
    try {
      unwrapGenerated(id ? await updateAssistantProvider(id, request) : await createAssistantProvider(request), "Couldn’t save the connection.");
      editing = null;
      error = null;
      if (id) {
        const { [id]: _stale, ...rest } = catalogs;
        catalogs = rest;
      }
      await refresh();
    } catch (err) {
      error = err instanceof Error ? err.message : "Couldn’t save the connection.";
    } finally {
      saving = false;
    }
  }

  async function saveAssignment(role: string, providerId: string | null, model: string | null, reasoningEffort: string | null, maxOutputTokens: number | null) {
    try {
      const saved = unwrapGenerated<AssistantModelAssignmentView>(
        await saveAssistantModelAssignment(role, { providerId, model, reasoningEffort, maxOutputTokens }),
        "Couldn’t save the model.",
      );
      assignments = assignments.map((item) => (item.role === role ? saved : item));
      void session.refreshAi();
      syncPanel();
      status = unwrapGenerated<AssistantStatus>(await getAssistantStatus(), "Couldn’t read assistant status.");
      return null;
    } catch (err) {
      return err instanceof Error ? err.message : "Couldn’t save the model.";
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

  async function setEnabled(provider: AssistantProviderView, enabled: boolean) {
    toggling = provider.id;
    try {
      unwrapGenerated(await updateAssistantProvider(provider.id, {
        name: provider.name, kind: provider.kind, endpoint: provider.endpoint, apiKey: null, clearApiKey: false,
        enabled, egressCategories: [...provider.egressCategories],
      }), "Couldn’t change the connection.");
      error = null;
      await refresh(true);
    } catch (err) {
      error = err instanceof Error ? err.message : "Couldn’t change the connection.";
    } finally {
      toggling = null;
    }
  }

  function shares(provider: AssistantProviderView) {
    const labels = EGRESS_OPTIONS.filter((option) => provider.egressCategories.includes(option.value)).map((option) => option.label);
    return labels.length ? labels.join(", ") : "nothing";
  }

  async function confirmDelete() {
    if (!deleting) return;
    await deleteAssistantProvider(deleting.id);
    deleting = null;
    await refresh();
  }

  function spending(account: AssistantProviderAccountView): string {
    const used = `${formatUsd(Number(account.usageUsd))} used`;
    return account.remainingUsd == null ? used : `${used} · ${formatUsd(Number(account.remainingUsd))} left`;
  }
</script>

<div class="flex flex-col gap-5">
  {#if error}
    <Alert.Root variant="destructive"><AlertTriangle /><Alert.Description>{error}</Alert.Description>
      <Alert.Action><Button variant="secondary" size="sm" onclick={() => void refresh()}>Retry</Button></Alert.Action>
    </Alert.Root>
  {/if}

  {#if loading}
    <StatePlaceholder icon={Bot} title="Loading assistant" busy />
  {:else}
    <section id="assistant-connections" class="scroll-mt-20 space-y-2.5">
      <h2 class="text-kicker text-text-secondary">Connections</h2>
      <Panel class="px-4">
        <div class="divide-y divide-border-subtle">
          <ChatGptConnections bind:this={chatGpt} bind:open={chatGptOpen} {providers} {usage} refresh={() => refresh(true)} />

          {#each shared as provider (provider.id)}
            {@const result = tests[provider.id]}
            {@const account = accounts[provider.id]}
            {@const openRouter = provider.kind === ASSISTANT_PROVIDER_KIND.openRouter}
            {@const ready = provider.enabled && (!openRouter || provider.hasApiKey)}
            <div class="flex flex-col gap-2 py-4 text-sm">
              <div class="flex items-start gap-x-4">
                <AssistantConnectionMark {provider} />
                <div class="min-w-0 flex-1">
                  <p class="flex flex-wrap items-center gap-2 font-heading font-medium text-text-primary">
                    <StatusLed status={ready ? "active" : "idle"} />
                    {provider.name}
                    {#if !provider.enabled}<Badge>Off</Badge>{/if}
                    {#if openRouter && !provider.hasApiKey}<Badge>Not signed in</Badge>{/if}
                  </p>
                  <p class="mt-0.5 truncate tabular-nums text-mono-sm text-text-muted">
                    {BILLING_LABELS[billingOf(provider)]} · {kindLabel(provider.kind)}{provider.endpoint ? ` · ${provider.endpoint}` : ""}{account ? ` · ${spending(account)}` : ""}
                  </p>
                  {#if usage[provider.id]}<p class="mt-0.5 text-text-secondary">Used for {usage[provider.id]}</p>{/if}
                  <p class="mt-0.5 text-xs text-text-muted">Shares {shares(provider).toLowerCase()}</p>
                  <div class="mt-3 flex flex-wrap items-center gap-2">
                  {#if openRouter}
                    <Button variant="secondary" size="sm" disabled={connecting} onclick={() => void connectOpenRouter(provider.id)}>
                      {provider.hasApiKey ? "Sign in again" : "Sign in"}
                    </Button>
                  {/if}
                  <Button variant="secondary" size="sm" disabled={result === "running" || !provider.enabled} onclick={() => void test(provider)}>
                    {result === "running" ? "Testing…" : "Test"}
                  </Button>
                  <Button variant="ghost" size="sm" aria-expanded={editing?.provider?.id === provider.id}
                    onclick={() => (editing = editing?.provider?.id === provider.id ? null : { provider })}>Edit</Button>
                  <Button variant="ghost" size="sm" onclick={() => (deleting = provider)}>Remove</Button>
                  </div>
                </div>
                <Toggle ariaLabel={`Use ${provider.name}`} checked={provider.enabled} disabled={toggling === provider.id}
                  onchange={(value) => void setEnabled(provider, value)} />
              </div>
              {#if result && result !== "running"}
                <p class="flex items-center gap-2 text-mono-sm {result.ok ? 'text-text-secondary' : 'text-error-text'}" role="status">
                  <StatusLed status={result.ok ? "active" : "error"} />
                  {result.ok ? `${result.message} · ${result.elapsedMilliseconds} ms` : result.message}
                </p>
              {/if}
            </div>
            {#if editing?.provider?.id === provider.id}
              <div class="py-4">
                {#key provider.id}
                  <AssistantProviderForm {provider} {saving} onSave={(id, request) => void saveProvider(id, request)} onCancel={() => (editing = null)} />
                {/key}
              </div>
            {/if}
          {/each}

          {#if signIn}
            <div class="flex flex-col gap-3 py-4">
              <p class="font-heading text-sm font-medium text-text-primary">OpenRouter code</p>
              <div class="flex flex-wrap items-end gap-2">
                <div class="min-w-0 flex-1 basis-64">
                  <TextField label="Code" value={signIn.code} onChange={(value) => signIn && (signIn.code = value)} autocomplete="off" />
                </div>
                <Button size="sm" disabled={connecting || !signIn.code.trim()}
                  onclick={() => signIn && void finishSignIn(signIn.start.state, signIn.code, signIn.providerId)}>Connect</Button>
                <a class={buttonVariants({ variant: "ghost", size: "sm" })} href={signIn.start.authorizationUrl} target="_blank" rel="noopener">
                  <ExternalLink class="size-4" />Open OpenRouter
                </a>
                <Button variant="ghost" size="sm" onclick={() => (signIn = null)}>Cancel</Button>
              </div>
            </div>
          {/if}

          {#if editing && !editing.provider}
            <div class="py-4">
              <AssistantProviderForm provider={null} {saving} onSave={(id, request) => void saveProvider(id, request)} onCancel={() => (editing = null)} />
            </div>
          {/if}

          {#if !adding}
            {#if !providers.length}
              <SettingsRow label="ChatGPT plan" description="Chat with your ChatGPT subscription. Requests use your plan limits.">
                {#snippet media()}<AssistantConnectionMark provider={{ kind: ASSISTANT_PROVIDER_KIND.chatGpt, name: "ChatGPT" }} />{/snippet}
                <Button size="sm" onclick={() => chatGpt?.begin()}>
                  <img class="size-4 brightness-0" src="/icons/model-labs/openai.svg" alt="" />Continue with ChatGPT
                </Button>
              </SettingsRow>
              <SettingsRow label="OpenRouter" description="Hosted models from many labs, billed through your OpenRouter key.">
                {#snippet media()}<AssistantConnectionMark provider={{ kind: ASSISTANT_PROVIDER_KIND.openRouter, name: "OpenRouter" }} />{/snippet}
                <Button variant="secondary" size="sm" disabled={connecting} onclick={() => void connectOpenRouter(null)}>Connect OpenRouter</Button>
              </SettingsRow>
              <SettingsRow label="Other provider" description="An OpenAI-compatible server such as Ollama or LM Studio, or the Anthropic API.">
                {#snippet media()}<span aria-hidden="true" class="grid size-9 place-items-center rounded-sm border border-border-subtle bg-surface-2 text-text-secondary"><Server class="size-4" /></span>{/snippet}
                <Button variant="secondary" size="sm" onclick={() => (editing = { provider: null })}>Add provider</Button>
              </SettingsRow>
            {:else}
              <div class="flex flex-wrap items-center gap-2 py-3">
                <Button variant="ghost" size="sm" onclick={() => chatGpt?.begin()}>
                  <img class="size-4 invert" src="/icons/model-labs/openai.svg" alt="" />{providers.some(p => p.kind === ASSISTANT_PROVIDER_KIND.chatGpt) ? "Add ChatGPT account" : "Continue with ChatGPT"}
                </Button>
                <Button variant="ghost" size="sm" disabled={connecting} onclick={() => void connectOpenRouter(null)}><Plus class="size-4" />Connect OpenRouter</Button>
                <Button variant="ghost" size="sm" onclick={() => (editing = { provider: null })}><Plus class="size-4" />Other provider</Button>
              </div>
            {/if}
          {/if}
        </div>
      </Panel>
    </section>

    {#if providers.length}
      <section id="assistant-models" class="scroll-mt-20 space-y-2.5">
        <h2 class="text-kicker text-text-secondary">Models</h2>
        <Panel class="px-4">
          <AssistantRoutingTable {assignments} {providers} {catalogs} {loadCatalog} onSave={saveAssignment} notes={columnNotes}>
            {#snippet afterChat()}
              {#if chatAssignment && shared.length}
                <div class="routing-row" id="assistant-chat-menu-row">
                  <div class="routing-work"><span class="font-heading text-sm font-medium text-text-primary">Chat menu</span></div>
                  <div class="routing-model routing-model-span flex min-w-0 items-center gap-2 text-sm">
                    {#if chatMenuEntries.length}
                      <span class="flex shrink-0 -space-x-1" aria-hidden="true">
                        {#each chatMenuEntries.slice(0, 5) as entry (`${entry.providerId}|${entry.model}`)}
                          <span class="grid size-6 place-items-center rounded-full border border-border-subtle bg-surface-2 ring-2 ring-surface-1">
                            <AssistantLabMark lab={modelLab(entry)} size="sm" />
                          </span>
                        {/each}
                      </span>
                      <span class="truncate text-text-secondary">{chatMenuCount} more {chatMenuCount === 1 ? "model" : "models"} to switch to in chat</span>
                    {:else}
                      <span class="text-text-muted">Only the Chat model</span>
                    {/if}
                  </div>
                  <div class="routing-choices"></div>
                  <div class="routing-action">
                    <Button variant="secondary" size="sm" aria-expanded={chatMenuOpen} aria-controls="assistant-chat-menu"
                      onclick={() => (chatMenuOpen = !chatMenuOpen)}>{chatMenuOpen ? "Close" : "Edit"}</Button>
                  </div>
                  <div id="assistant-chat-menu" class="routing-detail" hidden={!chatMenuOpen}>
                    <AssistantChatMenuCard providers={shared} {catalogs} {loadCatalog} required={chatAssignment.requiredCapabilities}
                      revision={chatAssignment} bind:count={chatMenuCount} bind:entries={chatMenuEntries} onSaved={syncPanel} />
                  </div>
                </div>
              {/if}
            {/snippet}
          </AssistantRoutingTable>
        </Panel>
        {#if status}
          <p class="tabular-nums text-mono-sm text-text-muted">{status.indexedSubtitleTracks} subtitle tracks searchable</p>
        {/if}
      </section>
    {/if}

    {#if !error}
      <section class="space-y-2.5">
        <h2 class="text-kicker text-text-secondary">AI cleanup</h2>
        <Panel class="px-4">
          <div class="divide-y divide-border-subtle">
            <UpgradeModelSetup {assignments} {providers} seriesId={page.url.searchParams.get("series")} onSave={saveAssignment} />
            <ContentFinder />
            <MetadataMonitor settings {visionLabel} {frameLabel} />
          </div>
        </Panel>
      </section>
      {#key assistant?.visibility.showNsfw}
        <AssistantUsage showNsfw={assistant?.visibility.showNsfw ?? false} />
      {/key}
    {/if}
  {/if}
</div>

{#if deleting}
  <ConfirmDialog
    open
    title="Remove connection"
    message={`Remove ${deleting.name}, its saved key and the models chosen from it? Past conversations are kept.`}
    confirmLabel="Remove"
    danger
    onConfirm={confirmDelete}
    onClose={() => (deleting = null)}
  />
{/if}
