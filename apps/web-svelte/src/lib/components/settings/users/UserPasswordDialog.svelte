<script lang="ts">
  import { Loader2 } from "@lucide/svelte";
  import { Button, Dialog } from "@prismedia/ui-svelte";
  import { changePassword } from "$lib/api/auth";
  import type { UserResponse } from "$lib/api/generated/model";
  import { resetUserPassword } from "$lib/api/users";
  import PasswordField from "$lib/components/forms/PasswordField.svelte";

  interface Props {
    open: boolean;
    user: UserResponse | null;
    /** Self-service requires the current password and keeps this session active. */
    own?: boolean;
    onDone: () => void;
    onClose: () => void;
  }

  let { open, user, own = false, onDone, onClose }: Props = $props();
  let currentPassword = $state("");
  let newPassword = $state("");
  let confirm = $state("");
  let saving = $state(false);
  let error = $state("");

  $effect(() => {
    if (!open) {
      currentPassword = newPassword = confirm = error = "";
    }
  });

  const ready = $derived((!own || !!currentPassword) && newPassword.length >= 8 && confirm === newPassword);
  const title = $derived(own ? "Change password" : "Reset password");

  async function save() {
    if (saving || !ready || !user) return;
    saving = true;
    error = "";
    try {
      if (own) await changePassword({ currentPassword, newPassword });
      else await resetUserPassword(user.id, newPassword);
      onDone();
    } catch (err) {
      error = err instanceof Error ? err.message : "Failed to change the password.";
    } finally {
      saving = false;
    }
  }
</script>

{#if open && user}
  <Dialog {open} {onClose} ariaLabel={own ? title : title + " for " + user.username} dismissible={!saving} class="w-[min(26rem,calc(100vw-2rem))]">
    <form method="dialog" onsubmit={(event) => { event.preventDefault(); void save(); }}>
      <div class="space-y-1 border-b border-border-subtle p-4">
        <h2 class="font-heading text-base font-semibold">{title}</h2>
        <p class="text-xs leading-relaxed text-text-muted [overflow-wrap:anywhere]">
          {own ? "Other devices will be signed out. This browser stays signed in." : user.username + " will be signed out on every device."}
        </p>
      </div>
      <div class="space-y-4 p-4">
        {#if own}
          <PasswordField label="Current password" value={currentPassword} onChange={(v) => currentPassword = v} disabled={saving} autocomplete="current-password" />
        {/if}
        <PasswordField
          label="New password" value={newPassword} disabled={saving}
          onChange={(v) => newPassword = v} autocomplete="new-password"
          helper="Use at least 8 characters."
          error={newPassword.length > 0 && newPassword.length < 8 ? "At least 8 characters." : undefined}
        />
        <PasswordField
          label="Confirm new password" value={confirm} disabled={saving}
          onChange={(v) => confirm = v} autocomplete="new-password"
          error={confirm.length > 0 && confirm !== newPassword ? "Passwords do not match." : undefined}
        />
        {#if error}<p class="text-xs text-status-error-text" role="alert">{error}</p>{/if}
      </div>
      <div class="flex flex-wrap justify-end gap-2 border-t border-border-subtle px-4 py-3">
        <Button type="button" variant="ghost" onclick={onClose} disabled={saving}>Cancel</Button>
        <Button type="submit" variant="primary" disabled={saving || !ready}>
          {#if saving}<Loader2 class="animate-spin" />{/if}
          {title}
        </Button>
      </div>
    </form>
  </Dialog>
{/if}
