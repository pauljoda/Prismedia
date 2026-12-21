<script lang="ts">
  import { onMount } from "svelte";
  import { Button, Dialog, Toggle } from "@prismedia/ui-svelte";
  import { TextAreaField } from "$lib/components/forms";
  import { getAssistantPreferences, saveAssistantPreferences } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import type { AssistantPreferences } from "$lib/api/generated/model";
  import { useSession } from "$lib/stores/session.svelte";

  let { addition, close }: { addition: string; close: () => void } = $props();
  const session = useSession();
  let loaded = $state(false);
  let saving = $state(false);
  let error = $state("");
  let chat = $state("");
  let upgrade = $state("");
  let activity = $state(true);
  const invalid = $derived(chat.length > 2000 || upgrade.length > 2000);

  async function load() {
    error = "";
    try {
      const notes = unwrapGenerated<AssistantPreferences>(await getAssistantPreferences(), "Couldn’t load memory.");
      chat = [notes.chatNotes, addition].filter(Boolean).join("\n");
      upgrade = notes.upgradeNotes ?? "";
      activity = notes.showActivity ?? true;
      loaded = true;
    } catch { error = "Couldn’t load memory. Your saved notes are unchanged."; }
  }
  onMount(() => { void load(); });
  async function save() {
    if (!loaded || invalid || saving) return;
    saving = true;
    error = "";
    try {
      unwrapGenerated(await saveAssistantPreferences({
        chatNotes: chat.trim() || null, upgradeNotes: upgrade.trim() || null, showActivity: activity,
      }), "Couldn’t save memory.", [204]);
      session.assistantActivityRevision++;
      close();
    } catch { error = "Couldn’t save memory. Try again."; }
    finally { saving = false; }
  }
</script>

<Dialog open ariaLabel="Assistant memory" onClose={close} dismissible={!saving} class="w-[32rem] gap-4 p-5">
  <h2 class="font-heading text-lg font-semibold">Memory</h2>
  {#if error}<p role="alert" class="text-sm text-error-text">{error}</p>{/if}
  {#if loaded}
    <TextAreaField label="For my chats" value={chat} onChange={v => chat = v} disabled={saving}
      placeholder="I prefer English audio, short recommendations and no spoilers."
      helper="Sent to the model you choose when you send a message. Only notes you save here are remembered across chats."
      error={chat.length > 2000 ? "Use 2,000 characters or fewer." : undefined} />
    {#if session.isAdmin}
      <TextAreaField label="For my AI Upgrades" value={upgrade} onChange={v => upgrade = v} rows={3} disabled={saving}
        placeholder="Prefer original framing, English dialogue and releases without watermarks."
        helper="Sent separately to the background model when ranking replacements for series you approved. Each series’ own instructions take priority."
        error={upgrade.length > 2000 ? "Use 2,000 characters or fewer." : undefined} />
    {/if}
    <div class="flex items-center justify-between gap-2 text-sm">
      Assistant activity in Notifications
      <Toggle ariaLabel="Assistant activity in Notifications" checked={activity} disabled={saving} onchange={value => activity = value} />
    </div>
    <div class="flex flex-wrap items-center justify-end gap-2">
      <Button class="mr-auto" size="sm" variant="ghost" disabled={saving || (!chat && !upgrade)}
        onclick={() => { chat = ""; upgrade = ""; }}>Clear notes</Button>
      <Button size="sm" variant="ghost" disabled={saving} onclick={close}>Cancel</Button>
      <Button size="sm" disabled={saving || invalid} onclick={save}>{saving ? "Saving…" : "Save"}</Button>
    </div>
  {:else if error}
    <Button size="sm" onclick={load}>Try again</Button>
    <Button size="sm" variant="ghost" onclick={close}>Close</Button>
  {:else}
    <p class="text-sm text-text-secondary" role="status">Loading your notes…</p>
  {/if}
</Dialog>
