<script lang="ts">
  import { Loader2 } from "@lucide/svelte";
  import { Badge, Button, Checkbox, Dialog, SearchInput, Select, Toggle } from "@prismedia/ui-svelte";
  import { USER_ROLE, type UserRoleCode } from "$lib/api/generated/codes";
  import type { LibraryRoot, UserResponse, UserUpdateRequest } from "$lib/api/generated/model";
  import { createUser, replaceLibraryAccessForUser, updateUser } from "$lib/api/users";
  import FormField from "$lib/components/forms/FormField.svelte";
  import TextField from "$lib/components/forms/TextField.svelte";
  import PasswordField from "$lib/components/forms/PasswordField.svelte";

  interface Props {
    open: boolean;
    user: UserResponse | null;
    libraries: LibraryRoot[];
    isSelf?: boolean;
    onSaved: (user: UserResponse) => void;
    /** Reflect an account write that succeeded even if the grant write failed. */
    onPartial: (user: UserResponse) => void;
    onClose: () => void;
  }

  let { open, user, libraries, isSelf = false, onSaved, onPartial, onClose }: Props = $props();
  let username = $state("");
  let displayName = $state("");
  let password = $state("");
  let role = $state<UserRoleCode>(USER_ROLE.member);
  let allowNsfw = $state(false);
  let canCreateLibraries = $state(false);
  let canRequestContent = $state(false);
  let enabled = $state(true);
  let libraryRootIds = $state<string[]>([]);
  let query = $state("");
  let saving = $state(false);
  let error = $state("");
  let savedAccount = $state<UserResponse | null>(null);

  const isAdmin = $derived(role === USER_ROLE.admin);
  const locked = $derived(saving || !!savedAccount);
  // A missing snapshot is unknown. Only an explicit array can be safely replaced.
  const hasSnapshot = $derived(!user || Array.isArray(user.libraryRootIds));
  const initialIds = $derived(user?.libraryRootIds ?? []);
  // The server also revokes restricted grants when this permission is removed.
  const priorIds = $derived(user?.allowNsfw && !allowNsfw ? withoutRestrictedGrants(initialIds) : initialIds);
  const accessChanged = $derived(hasSnapshot && !isAdmin && (priorIds.length !== libraryRootIds.length ||
    priorIds.some(id => !libraryRootIds.includes(id))));
  const grantable = $derived(libraries.filter(root => allowNsfw || !root.isNsfw));
  const matches = $derived(grantable.filter(root => root.label.toLowerCase().includes(query.trim().toLowerCase())));
  const removedNsfw = $derived(user?.allowNsfw && !allowNsfw && (!hasSnapshot || priorIds.length !== initialIds.length));
  const patch = $derived.by(() => {
    const changes: UserUpdateRequest = {};
    if (!user) return changes;
    if (username.trim() !== user.username) changes.username = username.trim();
    if (displayName.trim() !== user.displayName) changes.displayName = displayName.trim();
    if (!isSelf && role !== user.role) changes.role = role;
    if (!isSelf && enabled !== user.enabled) changes.enabled = enabled;
    if (allowNsfw !== user.allowNsfw) changes.allowNsfw = allowNsfw;
    if (!isAdmin && canCreateLibraries !== user.canCreateLibraries) changes.canCreateLibraries = canCreateLibraries;
    if (!isAdmin && canRequestContent !== user.canRequestContent) changes.canRequestContent = canRequestContent;
    return changes;
  });
  const accountChanged = $derived(!!Object.keys(patch).length);
  const validUsername = $derived(username.trim().length > 0 && username.trim().length <= 64);
  const ready = $derived(!!savedAccount || (validUsername && (user ? accountChanged || accessChanged : password.length >= 8)));

  $effect(() => {
    password = "";
    savedAccount = null;
    if (!open) return;
    username = user?.username ?? "";
    displayName = user?.displayName ?? "";
    role = user?.role ?? USER_ROLE.member;
    allowNsfw = user?.allowNsfw ?? false;
    canCreateLibraries = user?.canCreateLibraries ?? false;
    canRequestContent = user?.canRequestContent ?? false;
    enabled = user?.enabled ?? true;
    libraryRootIds = [...(user?.libraryRootIds ?? [])];
    query = error = "";
  });

  function setAllowNsfw(value: boolean) {
    allowNsfw = value;
    if (!value) libraryRootIds = withoutRestrictedGrants(libraryRootIds);
  }

  function withoutRestrictedGrants(ids: string[]) {
    const restricted = new Set(libraries.filter(root => root.isNsfw).map(root => root.id));
    return ids.filter(id => !restricted.has(id));
  }

  function setGrant(rootId: string, checked: boolean) {
    libraryRootIds = checked ? [...new Set([...libraryRootIds, rootId])] : libraryRootIds.filter(id => id !== rootId);
  }

  async function save() {
    if (saving || !ready) return;
    saving = true;
    error = "";
    try {
      let account = savedAccount ?? user;
      if (!account) {
        account = await createUser({
          username: username.trim(), displayName: displayName.trim() || null,
          password, role, allowNsfw, canCreateLibraries, canRequestContent, enabled,
        });
        password = "";
      } else if (!savedAccount && accountChanged) {
        account = await updateUser(account.id, patch);
      }

      // Grants are a separate endpoint. Never recreate an account or replay a
      // successful profile write when a library-access update needs a retry.
      if (hasSnapshot && !isAdmin && (accessChanged || savedAccount)) {
        try {
          await replaceLibraryAccessForUser(account.id, libraryRootIds);
        } catch (err) {
          if (!user || accountChanged) {
            savedAccount = { ...account, libraryRootIds: priorIds };
            onPartial(savedAccount);
          }
          throw err;
        }
      }
      const grants = hasSnapshot ? (isAdmin ? priorIds : libraryRootIds) : user?.libraryRootIds;
      onSaved({ ...account, libraryRootIds: grants });
    } catch (err) {
      error = err instanceof Error ? err.message : "Couldn’t save changes.";
    } finally {
      saving = false;
    }
  }
</script>

{#snippet permission(label: string, description: string, checked: boolean, change: (next: boolean) => void)}
  <div class="flex items-center gap-3 py-3">
    <div class="min-w-0 flex-1">
      <p class="text-sm font-medium">{label}</p>
      <p class="mt-0.5 text-xs leading-relaxed text-text-muted">{description}</p>
    </div>
    <Toggle {checked} disabled={locked} ariaLabel={label} onchange={change} />
  </div>
{/snippet}

{#if open}
  <Dialog
    {open} {onClose} ariaLabel={user ? "Edit " + user.username : "Add user"}
    dismissible={!saving} class="w-[min(46rem,calc(100vw-2rem))] overflow-hidden"
  >
    <div class="shrink-0 space-y-1 border-b border-border-subtle px-4 py-3.5 sm:px-5">
      <h2 class="font-heading text-lg font-semibold [overflow-wrap:anywhere]">
        {savedAccount ? "Finish library access" : user ? "Edit " + user.username : "Add user"}
      </h2>
      <p class="text-xs leading-relaxed text-text-muted">
        {isSelf ? "You can’t disable your own account or change your role." : "Permissions apply across Prismedia apps and OPDS readers."}
      </p>
    </div>

    <div class="min-h-0 flex-1 space-y-5 overflow-y-auto p-4 sm:p-5">
      {#if !savedAccount}
        <div class={["grid items-start gap-3", user ? "sm:grid-cols-3" : "sm:grid-cols-2"]}>
          <TextField label="Username" value={username} onChange={(v) => username = v} required disabled={locked}
            error={username.trim().length > 64 ? "Use 64 characters or fewer." : undefined} />
          <TextField label="Display name" value={displayName} onChange={(v) => displayName = v} placeholder="Optional" disabled={locked} />
          {#if !user}
            <PasswordField label="Password" value={password} onChange={(v) => password = v} autocomplete="new-password" required
              disabled={locked} helper="Use at least 8 characters."
              error={password.length > 0 && password.length < 8 ? "At least 8 characters." : undefined} />
          {/if}
          <FormField label="Role">
            <Select
              ariaLabel="Role"
              options={[{ value: USER_ROLE.member, label: "Member" }, { value: USER_ROLE.admin, label: "Administrator" }]}
              value={role}
              disabled={isSelf || locked}
              onchange={(value) => role = value as UserRoleCode}
            />
          </FormField>
        </div>
      {:else}
        <p class="text-sm text-status-warning-text [overflow-wrap:anywhere]" role="status">
          Account saved for {savedAccount.username}. Library access couldn’t be saved. Retry to apply just the library changes.
        </p>
      {/if}

      <div class="grid items-start gap-5" class:split={!savedAccount}>
        {#if !savedAccount}
          <section class="min-w-0 space-y-2.5">
            <h3 class="text-kicker text-text-secondary">Permissions</h3>
            <div class="surface-well divide-y divide-border-subtle px-3">
              {#if !isSelf}
                {@render permission("Account enabled", "Disabling signs out all devices and blocks sign-in.", enabled, value => enabled = value)}
              {/if}
              {#if !isAdmin}
                {@render permission("Can create libraries", "Create libraries and set up Photo Backup on iPhone or iPad.", canCreateLibraries, value => canCreateLibraries = value)}
                {@render permission("Can request content", "Request media in accessible libraries.", canRequestContent, value => canRequestContent = value)}
              {/if}
              {@render permission("Allow NSFW content", "Allow flagged media and NSFW libraries.", allowNsfw, setAllowNsfw)}
            </div>
          </section>
        {/if}
        <section class="min-w-0 space-y-2.5">
          <div class="flex items-center justify-between gap-2">
            <h3 class="text-kicker text-text-secondary">Library access</h3>
            {#if !isAdmin && hasSnapshot}<span class="text-xs text-text-muted" aria-live="polite">{libraryRootIds.length} selected</span>{/if}
          </div>
          {#if isAdmin}
            <p class="surface-well p-3 text-sm leading-relaxed text-text-secondary">
              Administrators manage server settings, users, requests and all libraries. NSFW visibility still follows the account permission.
            </p>
          {:else if !hasSnapshot}
            <p class="surface-well p-3 text-sm leading-relaxed text-text-secondary">
              Library access is unavailable. Refresh the users list before changing grants.
            </p>
          {:else}
            {#if grantable.length > 4 || query}
              <SearchInput ariaLabel="Search libraries" placeholder="Search libraries" bind:value={query} />
            {/if}
            <div class="surface-well divide-y divide-border-subtle px-3">
              {#each matches as library (library.id)}
                <label class="flex cursor-pointer items-center gap-2.5 py-3 text-sm">
                  <Checkbox size="md" aria-label={library.label} disabled={saving}
                    checked={libraryRootIds.includes(library.id)} onchange={checked => setGrant(library.id, checked)} />
                  <span class="min-w-0 flex-1 [overflow-wrap:anywhere]">{library.label}</span>
                  {#if library.isNsfw}<Badge variant="warning">NSFW</Badge>{/if}
                </label>
              {:else}
                <p class="py-3 text-xs text-text-muted">{query ? "No matching libraries." : "No available libraries."}</p>
              {/each}
            </div>
            {#if !allowNsfw && grantable.length !== libraries.length}
              <p class="text-xs leading-relaxed text-text-muted">NSFW libraries are hidden by this account’s permissions.</p>
            {/if}
          {/if}
          {#if removedNsfw && !savedAccount}
            <p class="text-xs text-status-warning-text" role="status">Saving removes existing NSFW library access.</p>
          {/if}
        </section>
      </div>
    </div>

    <div class="shrink-0 space-y-2 border-t border-border-subtle px-4 py-3 sm:px-5">
      {#if error}<p class="text-xs text-status-error-text [overflow-wrap:anywhere]" role="alert">{error}</p>{/if}
      <div class="flex flex-wrap justify-end gap-2">
        <Button variant="ghost" onclick={onClose} disabled={saving}>{savedAccount ? "Close" : "Cancel"}</Button>
        <Button variant="primary" onclick={() => void save()} disabled={saving || !ready}>
          {#if saving}<Loader2 class="animate-spin" />{/if}
          {savedAccount ? "Retry access" : !user ? "Create user" : patch.enabled === false ? "Disable and save" : "Save changes"}
        </Button>
      </div>
    </div>
  </Dialog>
{/if}

<style>
  .split {
    grid-template-columns: repeat(auto-fit, minmax(min(100%, 17rem), 1fr));
  }
</style>
