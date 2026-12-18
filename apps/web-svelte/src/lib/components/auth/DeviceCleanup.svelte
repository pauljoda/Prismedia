<script lang="ts">
  import { untrack } from "svelte";
  import { Button, TextInput, Toggle } from "@prismedia/ui-svelte";
  import type { DeviceCleanupSettings } from "$lib/api/generated/model";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";

  let { settings, saving, save }: {
    settings: DeviceCleanupSettings;
    saving: boolean;
    save: (settings: DeviceCleanupSettings) => Promise<void>;
  } = $props();

  let enabled = $state(untrack(() => settings.enabled));
  let value = $state(untrack(() => String(settings.days)));
  let confirming = $state(false);
  let error = $state("");
  const days = $derived(enabled ? Number(value) : Number(settings.days));
  const valid = $derived(Number.isInteger(days) && days >= 1 && days <= 90);
  const changed = $derived(enabled !== settings.enabled || days !== Number(settings.days));
  const interval = $derived(days === 1 ? "1 day" : days + " days");

  async function submit() {
    error = "";
    if (enabled && (!settings.enabled || days < Number(settings.days))) {
      confirming = true;
      return;
    }
    try {
      await save({ enabled, days });
    } catch {
      error = "Couldn’t save device settings. Try again.";
    }
  }
</script>

<div class="space-y-3 py-4">
  <div class="flex items-center justify-between gap-3">
    <div class="space-y-1">
      <label for="auto-clear-devices" class="text-sm font-medium">Auto clear stale devices</label>
      <p id="cleanup-detail" class="text-xs leading-relaxed text-text-secondary">
        {enabled ? "Sign out inactive devices on this account." : "Devices normally sign out after 90 days of inactivity."}
      </p>
    </div>
    <Toggle id="auto-clear-devices" ariaLabel="Auto clear stale devices" ariaDescribedby="cleanup-detail"
      checked={enabled} disabled={saving} onchange={(next) => { enabled = next; error = ""; }} />
  </div>
  {#if enabled || changed}
    <div class="flex flex-wrap items-center justify-between gap-3">
      {#if enabled}
        <label class="flex flex-wrap items-center gap-2 text-sm text-text-secondary">
          After
          <TextInput type="number" min="1" max="90" step="1" size="sm" class="w-20" {value}
            aria-label="Inactivity limit in days" disabled={saving} variant={valid ? "default" : "error"}
            oninput={(event) => { value = event.currentTarget.value; error = ""; }} />
          {days === 1 ? "day" : "days"}
        </label>
      {/if}
      {#if changed}
        <Button size="sm" class="ml-auto" disabled={!valid || saving} onclick={submit}>{saving ? "Saving…" : "Save changes"}</Button>
      {/if}
    </div>
  {/if}
  {#if !valid || error}
    <p role="alert" class="text-xs text-destructive">{valid ? error : "Enter a whole number from 1 to 90."}</p>
  {/if}
</div>

{#if confirming}
  <ConfirmDialog open title="Apply inactivity limit?"
    message={"Devices inactive for more than " + interval + " will be signed out immediately. They’ll need to sign in again."}
    confirmLabel="Apply limit" onConfirm={() => save({ enabled, days })} onClose={() => confirming = false} />
{/if}
