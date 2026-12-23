<script lang="ts">
  import { ArrowRightLeft, KeyRound, Loader2, UserRound, UsersRound } from "@lucide/svelte";
  import { Badge, Button, Panel, Toggle, buttonVariants } from "@prismedia/ui-svelte";
  import { logout, updateProfile } from "$lib/api/auth";
  import AccountDevices from "$lib/components/auth/AccountDevices.svelte";
  import UserAvatar from "$lib/components/auth/UserAvatar.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import TextField from "$lib/components/forms/TextField.svelte";
  import ManagePageHeader from "$lib/components/manage/ManagePageHeader.svelte";
  import UserPasswordDialog from "$lib/components/settings/users/UserPasswordDialog.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { useSession } from "$lib/stores/session.svelte";

  const session = useSession();
  const nsfw = useNsfw();
  let displayName = $state(session.user?.displayName ?? "");
  let saving = $state(false);
  let saved = $state(false);
  let error = $state("");
  let changingPassword = $state(false);
  let switching = $state(false);
  let sessionRefresh = $state(0);
  const canSave = $derived(!saving && !!displayName.trim() && displayName.trim() !== session.user?.displayName);

  async function saveProfile() {
    if (!canSave) return;
    saving = true;
    error = "";
    try {
      const updated = await updateProfile(displayName.trim());
      session.user = updated;
      displayName = updated.displayName;
      saved = true;
    } catch (err) {
      error = err instanceof Error ? err.message : "Failed to save profile.";
    } finally {
      saving = false;
    }
  }

  async function switchAccount() {
    // Never advance to another sign-in until this browser's session has ended.
    await logout();
    window.location.replace("/login?switch=1");
  }
</script>

<svelte:head>
  <title>Account · Prismedia</title>
</svelte:head>

{#if session.user}
  <div class="min-w-0 space-y-5">
    <ManagePageHeader title="Account" icon={UserRound}>
      {#snippet actions()}
        <Button variant="secondary" disabled={saving} onclick={() => switching = true}>
          <ArrowRightLeft />Switch account
        </Button>
      {/snippet}
    </ManagePageHeader>

    <div class="account-grid grid items-start gap-5">
      <div class="min-w-0 space-y-5">
        <section class="space-y-2.5">
          <h2 class="text-kicker text-text-secondary">Profile</h2>
          <Panel class="gap-4 p-4">
            <div class="flex items-center gap-3">
              <UserAvatar displayName={session.user.displayName} username={session.user.username} size="lg" />
              <div class="min-w-0 space-y-1 [overflow-wrap:anywhere]">
                <h3 class="font-heading text-lg font-semibold">{session.user.displayName}</h3>
                <div class="flex flex-wrap items-center gap-2">
                  <span class="tabular-nums text-xs text-text-muted">{session.user.username}</span>
                  <Badge>{session.isAdmin ? "Administrator" : "Member"}</Badge>
                </div>
              </div>
            </div>

            <form class="flex flex-wrap items-end gap-2" onsubmit={(event) => { event.preventDefault(); void saveProfile(); }}>
              <div class="min-w-0 flex-[1_1_12rem]">
                <TextField label="Display name" value={displayName} disabled={saving}
                  onChange={(name) => { displayName = name; saved = false; error = ""; }} />
              </div>
              <Button type="submit" variant="secondary" disabled={!canSave}>
                {#if saving}<Loader2 class="animate-spin" />{/if}Save profile
              </Button>
            </form>
            {#if error}<p role="alert" class="text-xs text-status-error-text">{error}</p>
            {:else if saved}<p role="status" class="text-xs text-status-success-text">Profile saved.</p>{/if}
            <div class="flex flex-wrap gap-2 border-t border-border-subtle pt-4">
              <Button variant="secondary" onclick={() => changingPassword = true}><KeyRound />Change password</Button>
              {#if session.isAdmin}
                <a class={buttonVariants({ variant: "ghost" })} href="/settings/users"><UsersRound />Manage users</a>
              {/if}
            </div>
            {#if sessionRefresh}
              <p role="status" class="text-xs text-status-success-text">Password changed. Other devices were signed out.</p>
            {/if}
          </Panel>
        </section>

        <section class="space-y-2.5">
          <h2 class="text-kicker text-text-secondary">Access</h2>
          <Panel class="divide-y divide-border-subtle px-4">
            {#if session.isAdmin}
              <div class="space-y-1 py-3.5">
                <p class="text-sm font-medium">Server administrator</p>
                <p class="text-xs leading-relaxed text-text-muted">Manage users, libraries, requests and server settings.</p>
              </div>
            {:else}
              {#each [["Create libraries and use Photo Backup", session.canCreateLibraries], ["Request content", session.canRequestContent]] as [label, allowed]}
                <div class="flex items-center justify-between gap-3 py-3.5 text-sm">
                  <span>{label}</span>
                  <span class="text-xs text-text-muted">{allowed ? "Allowed" : "Not allowed"}</span>
                </div>
              {/each}
            {/if}
            <div class="flex items-center gap-3 py-3.5">
              <div class="min-w-0 flex-1 space-y-1">
                <p class="text-sm font-medium">{session.allowNsfw ? "Show NSFW content" : "NSFW content"}</p>
                <p class="text-xs leading-relaxed text-text-muted">{session.allowNsfw ? "Applies to this browser only." : "Blocked for this account."}</p>
              </div>
              {#if session.allowNsfw}
                <Toggle ariaLabel="Show NSFW content" checked={nsfw.mode === "show"} onchange={(value) => nsfw.setMode(value ? "show" : "off")} />
              {/if}
            </div>
          </Panel>
        </section>
      </div>

      <AccountDevices refresh={sessionRefresh} />
    </div>
  </div>

  <UserPasswordDialog
    open={changingPassword}
    user={session.user}
    own
    onDone={() => { changingPassword = false; sessionRefresh++; }}
    onClose={() => changingPassword = false}
  />
  <ConfirmDialog
    open={switching}
    title="Switch account?"
    message="This signs you out of this browser. Enter the other account’s username and password to continue."
    confirmLabel="Sign out and switch"
    onConfirm={switchAccount}
    onClose={() => switching = false}
  />
{/if}

<style>
  .account-grid {
    grid-template-columns: repeat(auto-fit, minmax(min(100%, 22rem), 1fr));
  }
</style>
