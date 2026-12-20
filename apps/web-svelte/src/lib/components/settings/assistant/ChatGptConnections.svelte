<script lang="ts">
  import { onMount } from "svelte";
  import { goto } from "$app/navigation";
  import { Button, Checkbox, Panel, StatusLed } from "@prismedia/ui-svelte";
  import { ASSISTANT_EGRESS_CATEGORY as Egress, ASSISTANT_PROVIDER_KIND as Kind } from "$lib/api/generated/codes";
  import type { AssistantProviderView, ChatGptAccount, ChatGptAuthorization, ChatGptPermissions, ChatGptResult } from "$lib/api/generated/model";
  import { disconnectChatGpt, finishChatGptConnection, listChatGptAccounts, startChatGptConnection, updateChatGptConnection } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import { CHATGPT_USAGE } from "./assistant-providers";

  let { providers, refresh }: { providers: AssistantProviderView[]; refresh: () => Promise<void> } = $props();
  const personal = $derived(providers.filter(p => p.kind === Kind.chatGpt));
  let accounts = $state<ChatGptAccount[]>([]);
  let draft = $state<ChatGptPermissions | null>(null);
  let current = $state<AssistantProviderView | null>(null);
  let signingIn = $state(false);
  let removing = $state<AssistantProviderView | null>(null);
  let local = $state(false);
  let busy = $state(false);
  let error = $state("");
  let notice = $state("");
  let connected = $state(false);

  function permissions(provider: AssistantProviderView | null): ChatGptPermissions {
    return {
      personalRuntime: false, allowAutomation: !!provider?.allowAutomation,
      dialogue: !!provider?.egressCategories.includes(Egress.transcriptExcerpts),
      artwork: !!provider?.egressCategories.includes(Egress.artwork),
      frames: !!provider?.egressCategories.includes(Egress.frames),
    };
  }

  function edit(provider: AssistantProviderView | null, signIn: boolean) {
    current = provider;
    signingIn = signIn;
    draft = permissions(provider);
    error = notice = "";
    connected = false;
  }

  async function run(action: () => Promise<void>) {
    if (busy) return;
    busy = true;
    error = notice = "";
    connected = false;
    try { await action(); }
    catch (reason) { error = reason instanceof Error ? reason.message : "Couldn’t update ChatGPT."; }
    finally { busy = false; }
  }

  async function load() {
    accounts = unwrapGenerated<ChatGptAccount[]>(await listChatGptAccounts(), "Couldn’t read ChatGPT accounts.");
  }

  async function changed(response: { data: unknown; status: number }, success: string) {
    const result = unwrapGenerated<ChatGptResult>(response, "Couldn’t update ChatGPT.");
    draft = null;
    notice = result.notice ?? success;
    await refresh();
    await load();
  }

  async function save() {
    if (!draft?.personalRuntime) return;
    if (!draft.allowAutomation) draft.artwork = draft.frames = false;
    if (signingIn) {
      const result = unwrapGenerated<ChatGptAuthorization>(await startChatGptConnection({ providerId: current?.id ?? null, permissions: draft }), "Couldn’t start sign-in.");
      window.location.assign(result.authorizationUrl);
    } else if (current) {
      await changed(await updateChatGptConnection(current.id, draft, { resume: false }), "Sharing preferences saved.");
    }
  }

  onMount(() => {
    local = window.location.protocol === "http:" && ["localhost", "127.0.0.1"].includes(window.location.hostname);
    const receipt = new URLSearchParams(window.location.hash.slice(1)).get("chatgpt");
    void run(async () => {
      if (receipt) {
        await goto(window.location.pathname, { replaceState: true });
        await changed(await finishChatGptConnection({ receipt }), "Connected. Choose a Chat model below or select one in the assistant.");
        connected = accounts.some(a => a.connected);
      } else if (personal.length) await load();
    });
  });
</script>

{#each personal as provider (provider.id)}
  {@const account = accounts.find(item => item.providerId === provider.id)}
  <Panel class="flex flex-col gap-2 p-4 text-sm">
    <div class="flex flex-wrap items-center gap-3">
      <div class="min-w-0 flex-1 basis-56">
        <div class="flex items-center gap-2 font-heading font-semibold">
          <StatusLed status={account?.connected && !account.paused ? "active" : "idle"} />
          {provider.name}
        </div>
        <p class="mt-1 break-all text-text-secondary">{account?.label}</p>
        <p class="mt-1 text-xs text-text-muted">
          {account?.connected ? (provider.allowAutomation ? "Personal chat and background work" : "Personal chat only") : "Signed out"}
          · <a class="underline underline-offset-4" href={CHATGPT_USAGE} target="_blank" rel="noopener noreferrer">Manage usage</a>
        </p>
      </div>
      <div class="flex flex-wrap gap-2">
        {#if account?.connected}
          {#if account.paused}
            <Button size="sm" disabled={busy} onclick={() => void run(async () => changed(await updateChatGptConnection(provider.id,
              { ...permissions(provider), personalRuntime: true }, { resume: true }), "ChatGPT requests resumed."))}>Resume</Button>
          {/if}
          <Button size="sm" variant="outline" disabled={busy} onclick={() => edit(provider, false)}>Sharing</Button>
          <Button size="sm" variant="ghost" disabled={busy} onclick={() => (removing = provider)}>Sign out</Button>
        {/if}
        {#if !account?.connected || account.paused}
          <Button size="sm" variant="outline" disabled={busy} onclick={() => edit(provider, true)}>Sign in again</Button>
        {/if}
      </div>
    </div>
    {#if account?.notice}<p class="text-xs text-text-secondary">{account.notice}</p>{/if}
  </Panel>
{/each}

{#if error}<p role="alert" class="text-sm text-error-text">{error}</p>{/if}
{#if notice}
  <p role="status" class="text-sm text-text-secondary">{notice}
    {#if connected}<a class="underline underline-offset-4" href="#assistant-models">Choose model</a>{/if}
  </p>
{/if}
{#if draft}
  <Panel class="flex flex-col gap-3 p-4 text-sm">
    <p class="font-heading font-semibold">{current?.name ?? "Connect your ChatGPT plan"}</p>
    {#if signingIn && !local}
      <p class="text-text-secondary">Open Prismedia through HTTP on localhost to sign in. For a NAS or another computer, forward its Prismedia port to your computer over SSH and open Assistant settings through that local port.</p>
      <p class="text-xs text-text-muted">Use the same browser tab until OpenAI returns you to Prismedia. You can use your usual address afterward.</p>
    {:else}
      <p class="leading-relaxed text-text-secondary">
        Eligible ChatGPT plans can cover your requests. Each request can use plan limits or available credits.
        Prismedia sends OpenAI your prompts, recent chat context and relevant library details, including tool results.
        Your account label and encrypted credentials stay on this server.
        <a href={CHATGPT_USAGE} target="_blank" rel="noopener noreferrer" class="underline underline-offset-4">Review limits</a>
      </p>
      <label class="flex items-start gap-2.5"><Checkbox class="mt-0.5" checked={draft.personalRuntime} onchange={value => { if (draft) draft.personalRuntime = value; }} />
        I control this local server and will use this account only for myself.</label>
      <div class="flex flex-col gap-3 border-t border-border-subtle pt-3">
        <label class="flex items-start gap-2.5"><Checkbox class="mt-0.5" checked={draft.dialogue} onchange={value => { if (draft) draft.dialogue = value; }} />
          Share short dialogue excerpts from subtitle searches</label>
        <label class="flex items-start gap-2.5"><Checkbox class="mt-0.5" checked={draft.allowAutomation} onchange={value => { if (draft) draft.allowAutomation = value; }} />
          <span>Allow background work on my single-user server
            <span class="mt-1 block text-xs text-text-muted">Quick tasks and configured monitors may use your plan while you’re away. Choose Background and Vision models separately.</span>
          </span>
        </label>
        {#if draft.allowAutomation}
          <div class="ml-6 flex flex-col gap-2 text-text-secondary">
            <label class="flex items-center gap-2"><Checkbox checked={draft.artwork} onchange={value => { if (draft) draft.artwork = value; }} />Allow Vision to see artwork thumbnails</label>
            <label class="flex items-center gap-2"><Checkbox checked={draft.frames} onchange={value => { if (draft) draft.frames = value; }} />Allow Vision to see video stills, including faces and subtitles</label>
          </div>
        {/if}
      </div>
    {/if}
    <div class="flex flex-wrap gap-2">
      {#if !signingIn || local}
        <Button size="sm" disabled={busy || !draft.personalRuntime} onclick={() => void run(save)}>
          {busy ? "Connecting…" : signingIn ? "Continue with ChatGPT" : "Save preferences"}
        </Button>
      {/if}
      <Button size="sm" variant="ghost" disabled={busy} onclick={() => (draft = null)}>Cancel</Button>
    </div>
  </Panel>
{:else}
  <div>
    <Button size="sm" variant="outline" disabled={busy} onclick={() => edit(null, true)}>
      <img class="size-4 invert" src="/icons/model-labs/openai.svg" alt="" />
      {personal.length ? "Add ChatGPT account" : "Continue with ChatGPT"}
    </Button>
  </div>
{/if}
{#if removing}
  <ConfirmDialog open title="Sign out of ChatGPT?" message="This stops new requests for this connection and keeps its model choices and conversations for when you sign back in."
    confirmLabel="Sign out" onClose={() => (removing = null)} onConfirm={() => {
      const id = removing?.id;
      removing = null;
      if (id) void run(async () => changed(await disconnectChatGpt(id), "Signed out of ChatGPT."));
    }} />
{/if}
