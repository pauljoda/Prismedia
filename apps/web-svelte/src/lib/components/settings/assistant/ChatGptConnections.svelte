<script lang="ts">
  import { onMount } from "svelte";
  import { goto } from "$app/navigation";
  import { Badge, Button, Checkbox, StatusLed, TextInput, buttonVariants } from "@prismedia/ui-svelte";
  import { ASSISTANT_EGRESS_CATEGORY as Egress, ASSISTANT_PROVIDER_KIND as Kind } from "$lib/api/generated/codes";
  import type { AssistantProviderView, ChatGptAccount, ChatGptAuthorization, ChatGptPermissions, ChatGptResult } from "$lib/api/generated/model";
  import { disconnectChatGpt, finishChatGptConnection, listChatGptAccounts, startChatGptConnection, updateChatGptConnection } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import AssistantConnectionMark from "./AssistantConnectionMark.svelte";
  import { CHATGPT_USAGE } from "./assistant-providers";

  /**
   * Personal ChatGPT accounts as rows of the Connections panel, plus the consent form that signs in
   * or edits sharing. The parent owns the "Continue with ChatGPT" entry point and calls `begin()`.
   */
  let { providers, usage = {}, refresh, open = $bindable(false) }: {
    providers: AssistantProviderView[];
    /** Kinds of work each connection serves, by provider id, such as "Chat, Vision". */
    usage?: Record<string, string>;
    refresh: () => Promise<void>;
    /** Whether the consent form is showing, so the parent can hide its add actions. */
    open?: boolean;
  } = $props();
  const personal = $derived(providers.filter(p => p.kind === Kind.chatGpt));
  let accounts = $state<ChatGptAccount[]>([]);
  let draft = $state<ChatGptPermissions | null>(null);
  let current = $state<AssistantProviderView | null>(null);
  let signingIn = $state(false);
  let removing = $state<AssistantProviderView | null>(null);
  let secure = $state(false);
  let local = $state(false);
  let authorization = $state<URL | null>(null);
  let address = $state("");
  const expectedReturn = $derived(authorization?.searchParams.get("redirect_uri"));
  const returnMatches = $derived.by(() => {
    if (!expectedReturn || !address.startsWith(expectedReturn + "?") || address.includes("#")) return false;
    const query = new URLSearchParams(address.slice(expectedReturn.length + 1));
    return query.getAll("state").length === 1 && query.get("state") === authorization?.searchParams.get("state")
      && (query.has("error") || query.getAll("code").length === 1);
  });
  let busy = $state(false);
  let error = $state("");
  let notice = $state("");
  let connected = $state(false);

  function permissions(provider: AssistantProviderView | null): ChatGptPermissions {
    return {
      personalRuntime: false, allowAutomation: !!provider?.allowAutomation,
      dialogue: !!provider?.egressCategories.includes(Egress.transcriptExcerpts),
      artwork: !!provider?.egressCategories.includes(Egress.artwork),
      attachments: !!provider?.egressCategories.includes(Egress.attachments),
      frames: !!provider?.egressCategories.includes(Egress.frames),
    };
  }

  /** Opens the consent form for a new ChatGPT account. */
  export function begin() {
    edit(null, true);
  }

  $effect(() => { open = draft !== null; });

  function edit(provider: AssistantProviderView | null, signIn: boolean) {
    authorization = null;
    address = "";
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
      if (local) window.location.assign(result.authorizationUrl);
      else authorization = new URL(result.authorizationUrl);
    } else if (current) {
      await changed(await updateChatGptConnection(current.id, draft, { resume: false }), "Sharing preferences saved.");
    }
  }

  async function finishReturn() {
    if (!returnMatches) return;
    const callbackUrl = address;
    address = "";
    authorization = null;
    await changed(await finishChatGptConnection({ callbackUrl }), "Connected. Choose a Chat model below or select one in the assistant.");
    connected = accounts.some(a => a.connected);
  }

  onMount(() => {
    secure = window.location.protocol === "https:";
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

{#snippet form()}
  <div class="flex flex-col gap-4 py-4 text-sm" role="group" aria-labelledby="chatgpt-form-title">
    <p id="chatgpt-form-title" class="font-heading font-medium text-text-primary">{current ? `${current.name} sharing` : "Connect your ChatGPT plan"}</p>
    {#if authorization}
      <div class="flex max-w-prose flex-col gap-3 text-text-secondary">
        <p>Sign in with OpenAI in a new tab. When the address starts with <strong>127.0.0.1</strong>, copy the full address even if the page can’t load.</p>
        <a class={buttonVariants({ variant: "secondary", size: "sm" }) + " self-start"}
          href={authorization.href} target="_blank" rel="noopener noreferrer">Open ChatGPT sign-in ↗</a>
        <label class="flex flex-col gap-1.5 text-text-primary">
          Return address
          <TextInput type="password" autocomplete="off" autocapitalize="none" spellcheck={false} maxlength={16384}
            placeholder="Paste the full http://127.0.0.1:… address" value={address}
            oninput={(event) => (address = event.currentTarget.value.trim())} />
        </label>
        {#if address && !returnMatches}
          <p role="alert" class="text-error-text">Use the full return address from the tab you opened here.</p>
        {:else}
          <p class="text-xs">Only paste it here. It expires in eight minutes and works once.</p>
        {/if}
      </div>
    {:else if signingIn && !local && !secure}
      <p class="max-w-prose text-text-secondary">Open Prismedia over HTTPS to connect ChatGPT. On the server itself you can also use HTTP on localhost.</p>
    {:else}
      <p class="max-w-prose leading-relaxed text-text-secondary">
        Eligible ChatGPT plans can cover your requests. Each request can use plan limits or available credits.
        Prismedia sends OpenAI your prompts, recent chat context and relevant library details, including tool results.
        Your account label and encrypted credentials stay on this server.
        <a href={CHATGPT_USAGE} target="_blank" rel="noopener noreferrer" class="underline underline-offset-4">Review limits</a>
      </p>
      <label class="flex items-start gap-2.5 text-text-primary"><Checkbox class="mt-0.5" checked={draft?.personalRuntime ?? false} onchange={value => { if (draft) draft.personalRuntime = value; }} />
        I control this local server and will use this account only for myself.</label>
      <fieldset class="flex flex-col gap-3 border-t border-border-subtle pt-4">
        <legend class="sr-only">What ChatGPT may receive</legend>
        <label class="flex items-start gap-2.5"><Checkbox class="mt-0.5" checked={draft?.dialogue ?? false} onchange={value => { if (draft) draft.dialogue = value; }} />
          Share short dialogue excerpts from subtitle searches</label>
        <label class="flex items-start gap-2.5"><Checkbox class="mt-0.5" checked={draft?.attachments ?? false} onchange={value => { if (draft) draft.attachments = value; }} />
          Allow screenshots and text excerpts explicitly shared in chat</label>
        <label class="flex items-start gap-2.5"><Checkbox class="mt-0.5" checked={draft?.allowAutomation ?? false} onchange={value => { if (draft) draft.allowAutomation = value; }} />
          <span>Allow background work with my plan
            <span class="mt-0.5 block text-xs text-text-muted">Only administrators can enable this. Tasks and monitors you set up can use your plan while you’re away.</span>
          </span>
        </label>
        {#if draft?.allowAutomation}
          <div class="ml-6 flex flex-col gap-2.5 text-text-secondary">
            <p role="status" class="text-sm text-text-primary">Background work can change files and metadata in libraries you share with other users.</p>
            <label class="flex items-start gap-2.5"><Checkbox class="mt-0.5" checked={draft.artwork} onchange={value => { if (draft) draft.artwork = value; }} />Allow Vision to see artwork thumbnails</label>
            <label class="flex items-start gap-2.5"><Checkbox class="mt-0.5" checked={draft.frames} onchange={value => { if (draft) draft.frames = value; }} />Allow Vision to see video stills, including faces and subtitles</label>
          </div>
        {/if}
      </fieldset>
    {/if}
    <div class="flex flex-wrap gap-2">
      {#if authorization}
        <Button size="sm" disabled={busy || !returnMatches} onclick={() => void run(finishReturn)}>Finish sign-in</Button>
      {:else if !signingIn || local || secure}
        <Button size="sm" disabled={busy || !draft?.personalRuntime} onclick={() => void run(save)}>
          {busy ? "Connecting…" : signingIn ? "Continue with ChatGPT" : "Save preferences"}
        </Button>
      {/if}
      <Button size="sm" variant="ghost" disabled={busy} onclick={() => { draft = null; address = ""; authorization = null; error = ""; }}>Cancel</Button>
    </div>
  </div>
{/snippet}

{#each personal as provider (provider.id)}
  {@const account = accounts.find(item => item.providerId === provider.id)}
  {@const live = !!account?.connected && !account.paused}
  <div class="flex flex-col gap-2 py-4 text-sm">
    <div class="flex items-start gap-x-4">
      <AssistantConnectionMark {provider} />
      <div class="flex min-w-0 flex-1 flex-col gap-3">
      <div class="min-w-0">
        <p class="flex flex-wrap items-center gap-2 font-heading font-medium text-text-primary">
          <StatusLed status={live ? "active" : "idle"} />
          {provider.name}
          {#if account?.paused}<Badge>Paused</Badge>{:else if account && !account.connected}<Badge>Signed out</Badge>{/if}
        </p>
        {#if account?.label}<p class="mt-0.5 break-all text-text-secondary">{account.label}</p>{/if}
        <p class="mt-0.5 tabular-nums text-mono-sm text-text-muted">
          ChatGPT plan · {account?.connected ? (provider.allowAutomation ? "Chat and background work" : "Personal chat only") : "Signed out"}
          · <a class="underline underline-offset-4" href={CHATGPT_USAGE} target="_blank" rel="noopener noreferrer">Usage</a>
        </p>
        {#if usage[provider.id]}<p class="mt-0.5 text-text-secondary">Used for {usage[provider.id]}</p>{/if}
      </div>
      <div class="flex flex-wrap gap-2">
        {#if account?.connected}
          {#if account.paused}
            <Button size="sm" disabled={busy} onclick={() => void run(async () => changed(await updateChatGptConnection(provider.id,
              { ...permissions(provider), personalRuntime: true }, { resume: true }), "ChatGPT requests resumed."))}>Resume</Button>
          {/if}
          <Button size="sm" variant="secondary" disabled={busy || current?.id === provider.id && !!draft}
            aria-expanded={current?.id === provider.id && !!draft} onclick={() => edit(provider, false)}>Sharing</Button>
          <Button size="sm" variant="ghost" disabled={busy} onclick={() => (removing = provider)}>Sign out</Button>
        {/if}
        {#if !account?.connected || account.paused}
          <Button size="sm" variant="secondary" disabled={busy} onclick={() => edit(provider, true)}>Sign in again</Button>
        {/if}
      </div>
      </div>
    </div>
    {#if account?.notice}<p class="text-xs text-text-secondary">{account.notice}</p>{/if}
  </div>
  {#if draft && current?.id === provider.id}{@render form()}{/if}
{/each}

{#if draft && !current}{@render form()}{/if}

{#if error || notice}
  <div class="py-3 text-sm">
    {#if error}<p role="alert" class="text-error-text">{error}</p>{/if}
    {#if notice}
      <p role="status" class="text-text-secondary">{notice}
        {#if connected}<a class="underline underline-offset-4" href="#assistant-models">Choose model</a>{/if}
      </p>
    {/if}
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
