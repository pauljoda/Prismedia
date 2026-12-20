<!--
  Assistant connections and models. A connection is any provider: OpenRouter by sign-in, any
  OpenAI-compatible server (local or hosted) or the Anthropic API; none is preferred. Each kind of
  work then gets its own model, chosen only from models able to do it. Each connection receives
  only the data categories ticked for it, and there is never a silent fallback to another provider.
-->
<script lang="ts">
  import { onMount } from "svelte";
  import { useSession } from "$lib/stores/session.svelte";
  const session = useSession();
  import { page } from "$app/state";
  import { goto } from "$app/navigation";
  import { ExternalLink, Plus } from "@lucide/svelte";
  import { Badge, Button, Panel, StatusLed, buttonVariants } from "@prismedia/ui-svelte";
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
  import MetadataMonitor from "../assistant/MetadataMonitor.svelte";
  import UpgradeModelSetup from "./assistant/UpgradeModelSetup.svelte";
  import AssistantModelRoleCard from "./assistant/AssistantModelRoleCard.svelte";
  import AssistantProviderForm from "./assistant/AssistantProviderForm.svelte";
  import { formatUsd } from "./assistant/assistant-models";
  import { EGRESS_OPTIONS, kindLabel, openRouterCallback } from "./assistant/assistant-providers";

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

<div class="flex flex-col gap-4">
  {#if error}
    <p class="text-sm text-error-text" role="alert">{error}</p>
  {/if}

  <Panel class="p-4">
    <div class="flex flex-wrap items-center gap-x-6 gap-y-2 text-sm">
      <span class="flex items-center gap-2">
        <StatusLed status={status?.modelConfigured ? "active" : "idle"} />
        {status?.modelConfigured ? `${status.providerName} · ${status.model}` : "No chat model: dialogue search only"}
      </span>
      <span class="font-mono text-mono-sm text-text-muted">{status ? `${status.indexedSubtitleTracks} subtitle tracks searchable` : ""}</span>
    </div>
    {#if !loading && !error}
      <UpgradeModelSetup {assignments} {providers} seriesId={page.url.searchParams.get("series")} onSave={saveAssignment} />
      <MetadataMonitor settings {visionLabel} {frameLabel} />
    {/if}
  </Panel>

  <h3 id="assistant-connections" class="font-heading text-sm font-semibold text-text-primary">Connections</h3>

  {#if !loading}
    <div class="flex flex-col gap-2">
      <ChatGptConnections {providers} refresh={() => refresh(true)} />
      {#each shared as provider (provider.id)}
        {@const result = tests[provider.id]}
        {@const account = accounts[provider.id]}
        {@const openRouter = provider.kind === ASSISTANT_PROVIDER_KIND.openRouter}
        <Panel class="flex flex-col gap-3 p-4">
          <div class="flex flex-wrap items-start gap-3">
            <div class="min-w-56 flex-1">
              <p class="flex flex-wrap items-center gap-2 font-heading text-sm font-semibold text-text-primary">
                {provider.name}
                {#if !provider.enabled}<Badge>Off</Badge>{/if}
                {#if openRouter && !provider.hasApiKey}<Badge>Not signed in</Badge>{/if}
              </p>
              <p class="truncate font-mono text-mono-sm text-text-muted">
                {kindLabel(provider.kind)}{provider.endpoint ? ` · ${provider.endpoint}` : ""}{account ? ` · ${spending(account)}` : ""}
              </p>
              <p class="mt-1 text-mono-sm text-text-muted">
                Shares: {provider.egressCategories.length
                  ? EGRESS_OPTIONS.filter((option) => provider.egressCategories.includes(option.value)).map((option) => option.label).join(", ")
                  : "nothing"}
              </p>
            </div>
            <div class="flex flex-wrap gap-2">
              {#if openRouter}
                <Button variant="outline" size="sm" disabled={connecting} onclick={() => void connectOpenRouter(provider.id)}>
                  {provider.hasApiKey ? "Sign in again" : "Sign in"}
                </Button>
              {/if}
              <Button variant="outline" size="sm" disabled={result === "running" || !provider.enabled} onclick={() => void test(provider)}>Test</Button>
              <Button variant="outline" size="sm" onclick={() => (editing = { provider })}>Edit</Button>
              <Button variant="ghost" size="sm" onclick={() => (deleting = provider)}>Remove</Button>
            </div>
          </div>
          {#if result && result !== "running"}
            <p class="flex items-center gap-2 text-mono-sm {result.ok ? 'text-text-secondary' : 'text-error-text'}" role="status">
              <StatusLed status={result.ok ? "active" : "error"} />
              {result.ok ? `${result.message} · ${result.elapsedMilliseconds} ms` : result.message}
            </p>
          {/if}
        </Panel>
      {/each}
    </div>

    {#if signIn}
      <Panel class="flex flex-col gap-3 p-4">
        <h3 class="font-heading text-sm font-semibold text-text-primary">OpenRouter code</h3>
        <div class="flex flex-wrap items-end gap-2">
          <div class="min-w-64 flex-1">
            <TextField label="Code" value={signIn.code} onChange={(value) => signIn && (signIn.code = value)} autocomplete="off" />
          </div>
          <Button size="sm" disabled={connecting || !signIn.code.trim()}
            onclick={() => signIn && void finishSignIn(signIn.start.state, signIn.code, signIn.providerId)}>Connect</Button>
          <a class={buttonVariants({ variant: "ghost", size: "sm" })} href={signIn.start.authorizationUrl} target="_blank" rel="noopener">
            <ExternalLink class="size-4" />Open OpenRouter
          </a>
          <Button variant="ghost" size="sm" onclick={() => (signIn = null)}>Cancel</Button>
        </div>
      </Panel>
    {/if}

    {#if !editing && !signIn}
      <div class="flex flex-wrap gap-2">
        <Button variant="outline" size="sm" disabled={connecting} onclick={() => void connectOpenRouter(null)}>Connect OpenRouter</Button>
        <Button variant="ghost" size="sm" onclick={() => (editing = { provider: null })}><Plus class="size-4" />Add connection</Button>
      </div>
    {/if}
  {/if}

  {#if editing}
    {#key editing.provider?.id ?? "new"}
      <AssistantProviderForm provider={editing.provider} {saving} onSave={(id, request) => void saveProvider(id, request)} onCancel={() => (editing = null)} />
    {/key}
  {/if}

  {#if !loading && providers.length}
    <h3 id="assistant-models" class="font-heading text-sm font-semibold text-text-primary">Models</h3>
    <div class="flex flex-col gap-2">
      {#each assignments as assignment (assignment.role)}
        {#key assignment}
          <AssistantModelRoleCard {assignment} providers={assignment.role === ASSISTANT_MODEL_ROLE.chat
            ? providers : providers.filter(p => p.allowAutomation !== false)} {catalogs} {loadCatalog} onSave={saveAssignment} />
        {/key}
        {#if assignment.role === ASSISTANT_MODEL_ROLE.chat && shared.length}
          <AssistantChatMenuCard providers={shared} {catalogs} {loadCatalog} required={assignment.requiredCapabilities} revision={assignment} />
        {/if}
      {/each}
    </div>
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
