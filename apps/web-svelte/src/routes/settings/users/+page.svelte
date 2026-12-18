<script lang="ts">
  import { onMount } from "svelte";
  import { Ellipsis, KeyRound, Pencil, Power, ShieldUser, Trash2, UserPlus, UsersRound } from "@lucide/svelte";
  import { Badge, Button, DropdownMenu, Panel, SearchInput, Select, StatusLed, buttonVariants } from "@prismedia/ui-svelte";
  import { USER_ROLE } from "$lib/api/generated/codes";
  import type { LibraryRoot, UserResponse } from "$lib/api/generated/model";
  import { fetchLibraryRoots } from "$lib/api/settings";
  import { deleteUser, fetchUsers, updateUser } from "$lib/api/users";
  import BackLink from "$lib/components/BackLink.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import NameInputDialog from "$lib/components/entities/NameInputDialog.svelte";
  import ManagePageHeader from "$lib/components/manage/ManagePageHeader.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import UserAvatar from "$lib/components/auth/UserAvatar.svelte";
  import UserEditDialog from "$lib/components/settings/users/UserEditDialog.svelte";
  import UserPasswordDialog from "$lib/components/settings/users/UserPasswordDialog.svelte";
  import { useSession } from "$lib/stores/session.svelte";

  const session = useSession();
  let users = $state<UserResponse[]>([]);
  let libraries = $state<LibraryRoot[]>([]);
  let loading = $state(true);
  let error = $state("");
  let message = $state("");
  let editDialogOpen = $state(false);
  let editTarget = $state<UserResponse | null>(null);
  let passwordTarget = $state<UserResponse | null>(null);
  let deleteTarget = $state<UserResponse | null>(null);
  let statusTarget = $state<UserResponse | null>(null);
  let query = $state("");
  const filters = [
    { label: "All accounts", matches: () => true },
    { label: "Administrators", matches: (user: UserResponse) => user.role === USER_ROLE.admin },
    { label: "Members", matches: (user: UserResponse) => user.role === USER_ROLE.member },
    { label: "Disabled", matches: (user: UserResponse) => !user.enabled },
    { label: "No libraries", matches: (user: UserResponse) => user.role === USER_ROLE.member && user.libraryRootIds?.length === 0 },
  ];
  const options = filters.map(({ label }) => ({ label, value: label }));
  let selected = $state(filters[0].label);
  const filtered = $derived.by(() => {
    const filter = filters.find(item => item.label === selected) ?? filters[0];
    const words = query.toLowerCase().trim().split(/\s+/);
    return users.flatMap(user => {
      if (!filter.matches(user)) return [];
      const identity = [user.displayName, user.username, roleLabel(user), accessSummary(user)].join(" ").toLowerCase();
      const remaining = words.filter(word => !identity.includes(word));
      if (!remaining.length) return [{ user, libraryMatch: "" }];
      const roots = libraries.filter(root =>
        (!root.isNsfw || user.allowNsfw) &&
        (user.role === USER_ROLE.admin || user.libraryRootIds?.includes(root.id)) &&
        remaining.every(word => root.label.toLowerCase().includes(word)));
      if (!roots.length) return [];
      const libraryMatch = roots.map(root => root.label).join(", ");
      return [{ user, libraryMatch }];
    });
  });

  function roleLabel(user: UserResponse) {
    return user.role === USER_ROLE.admin ? "Administrator" : "Member";
  }

  function accessSummary(user: UserResponse) {
    const admin = user.role === USER_ROLE.admin;
    const count = user.libraryRootIds?.length;
    const access = admin ? "Server settings" : count === undefined ? "Library access unavailable"
      : count === 0 ? "No libraries" : count === 1 ? "1 library" : count + " libraries";
    return [
      access,
      (admin || user.canCreateLibraries) && "Create libraries & Photo Backup",
      (admin || user.canRequestContent) && "Requests",
      user.allowNsfw && "NSFW",
    ].filter(Boolean).join(" · ");
  }

  onMount(() => { if (session.isAdmin) void load(); });

  async function load() {
    if (!session.isAdmin) return;
    loading = true;
    try {
      [users, libraries] = await Promise.all([fetchUsers(), fetchLibraryRoots()]);
      error = "";
    } catch (err) {
      error = err instanceof Error ? err.message : "Failed to load users.";
    } finally {
      loading = false;
    }
  }

  function flash(text: string) {
    message = text;
    setTimeout(() => { if (message === text) message = ""; }, 3000);
  }

  function openEditor(user: UserResponse | null) {
    editTarget = user;
    editDialogOpen = true;
  }

  function remember(saved: UserResponse) {
    users = users.some(user => user.id === saved.id)
      ? users.map(user => user.id === saved.id ? saved : user)
      : [...users, saved].sort((a, b) => a.username.localeCompare(b.username));
  }

  function onSaved(saved: UserResponse) {
    editDialogOpen = false;
    remember(saved);
    flash(editTarget ? "User saved." : "User created.");
    if (saved.id === session.user?.id) {
      // Browser visibility is initialized once from the account permission.
      if (session.user.allowNsfw !== saved.allowNsfw) window.location.reload();
      else session.user = saved;
    }
  }

  async function toggleEnabled() {
    const user = statusTarget;
    if (!user || user.id === session.user?.id) return;
    const updated = await updateUser(user.id, { enabled: !user.enabled });
    remember({ ...updated, libraryRootIds: user.libraryRootIds });
    flash(updated.enabled ? "User enabled." : "User disabled. All sessions were signed out.");
  }

  async function confirmRemoveUser(typedUsername?: string) {
    const user = deleteTarget;
    if (!user || user.id === session.user?.id) return;
    if (user.role === USER_ROLE.admin && typedUsername !== user.username) {
      throw new Error("Type " + user.username + " exactly to confirm.");
    }
    await deleteUser(user.id);
    users = users.filter(item => item.id !== user.id);
    flash("User deleted.");
  }
</script>

<svelte:head><title>Users · Settings · Prismedia</title></svelte:head>

{#if !session.isAdmin}
  <StatePlaceholder icon={ShieldUser} title="Administrator access required" description="Ask an administrator to manage user accounts." />
{:else}
  <div class="min-w-0 space-y-5">
    <div class="space-y-2">
      <BackLink fallback="/settings" label="Settings" variant="text" />
      <ManagePageHeader title="Users" icon={UsersRound}>
        {#snippet actions()}
          <Button variant="primary" disabled={loading || !!error} onclick={() => openEditor(null)}>
            <UserPlus />Add user
          </Button>
        {/snippet}
      </ManagePageHeader>
    </div>
    {#if loading}
      <StatePlaceholder icon={UsersRound} title="Loading users" busy />
    {:else if error}
      <StatePlaceholder icon={UsersRound} title="Couldn’t load users and libraries" description={error}>
        <Button variant="secondary" onclick={() => void load()}>Retry</Button>
      </StatePlaceholder>
    {:else}
      <div class="flex flex-wrap items-center gap-2">
        <div class="min-w-0 flex-[1_1_14rem]">
          <SearchInput ariaLabel="Search users" placeholder="Search names, permissions or libraries" bind:value={query} />
        </div>
        <div class="min-w-0 flex-[1_1_10rem] sm:flex-none sm:w-48">
          <Select ariaLabel="Filter users" {options} bind:value={selected} />
        </div>
      </div>
      {#if message}<p role="status" class="text-sm text-status-success-text">{message}</p>{/if}
      <section class="space-y-2.5">
        <h2 class="text-kicker text-text-secondary" aria-live="polite">Accounts · {filtered.length === users.length ? users.length : filtered.length + " of " + users.length}</h2>
        {#if filtered.length}
          <Panel class="@container divide-y divide-border-subtle">
            {#each filtered as { user, libraryMatch } (user.id)}
              {@const isSelf = user.id === session.user?.id}
              <article aria-label={user.username} class="grid grid-cols-[minmax(0,1fr)_auto] items-center gap-x-3 gap-y-2 p-4 @2xl:grid-cols-[1fr_1.2fr_auto] @2xl:gap-x-6">
                <div class="flex min-w-0 items-center gap-3">
                  <UserAvatar displayName={user.displayName} username={user.username} size="md" />
                  <div class="min-w-0 space-y-1 [overflow-wrap:anywhere]">
                    <h3 class="flex flex-wrap items-center gap-1.5 text-sm font-medium">
                      <span>{user.displayName}</span>
                      {#if isSelf}<Badge>You</Badge>{/if}
                    </h3>
                    <p class="text-xs text-text-muted">{user.username} · {roleLabel(user)}</p>
                  </div>
                </div>
                <div class="col-span-full space-y-1 text-xs leading-relaxed @2xl:col-span-1">
                  <div class="flex flex-wrap items-center gap-x-2 gap-y-1 text-text-secondary">
                    <span class="flex items-center gap-1.5"><StatusLed status={user.enabled ? "active" : "idle"} size="sm" />{user.enabled ? "Enabled" : "Disabled"}</span>
                    <span class="text-text-muted">{user.lastLoginAt ? "Last sign-in " + new Date(user.lastLoginAt).toLocaleDateString() : "Never signed in"}</span>
                  </div>
                  <p class="text-text-muted">{accessSummary(user)}</p>
                  {#if libraryMatch}
                    <p class="text-text-secondary [overflow-wrap:anywhere]">
                      {libraryMatch} · {user.role === USER_ROLE.admin ? "Administrator access" : "Library grant"}
                    </p>
                  {/if}
                </div>
                <div class="col-start-2 row-start-1 flex items-center gap-1 @2xl:col-start-3">
                  <Button variant="secondary" size="sm" aria-label={"Edit " + user.username} onclick={() => openEditor(user)}>
                    <Pencil />Edit
                  </Button>
                  <DropdownMenu.Root>
                    <DropdownMenu.Trigger class={buttonVariants({ variant: "ghost", size: "icon-sm" })} aria-label={"More actions for " + user.username}>
                      <Ellipsis />
                    </DropdownMenu.Trigger>
                    <DropdownMenu.Content align="end">
                      <DropdownMenu.Group>
                        <DropdownMenu.Item onSelect={() => passwordTarget = user}><KeyRound />Reset password</DropdownMenu.Item>
                        <DropdownMenu.Item disabled={isSelf} onSelect={() => statusTarget = user}><Power />{user.enabled ? "Disable" : "Enable"} user</DropdownMenu.Item>
                        <DropdownMenu.Separator />
                        <DropdownMenu.Item disabled={isSelf} onSelect={() => deleteTarget = user} class="text-status-error-text"><Trash2 />Delete user</DropdownMenu.Item>
                      </DropdownMenu.Group>
                    </DropdownMenu.Content>
                  </DropdownMenu.Root>
                </div>
              </article>
            {/each}
          </Panel>
        {:else}
          <StatePlaceholder icon={UsersRound} title="No matching users">
            <Button variant="secondary" onclick={() => { query = ""; selected = filters[0].label; }}>Clear filters</Button>
          </StatePlaceholder>
        {/if}
      </section>
    {/if}
  </div>

  <UserEditDialog
    open={editDialogOpen}
    user={editTarget}
    {libraries}
    isSelf={editTarget?.id === session.user?.id}
    {onSaved}
    onPartial={remember}
    onClose={() => (editDialogOpen = false)}
  />
  <UserPasswordDialog
    open={passwordTarget !== null}
    user={passwordTarget}
    onDone={() => {
      if (passwordTarget?.id === session.user?.id) window.location.replace("/login");
      passwordTarget = null;
      flash("Password reset. All sessions were signed out.");
    }}
    onClose={() => (passwordTarget = null)}
  />
  {#if statusTarget}
    <ConfirmDialog
      open
      title={(statusTarget.enabled ? "Disable " : "Enable ") + statusTarget.username + "?"}
      message={statusTarget.enabled ? "All sessions will end. They won’t be able to sign in until you enable this account." : "They can sign in again with their existing permissions."}
      confirmLabel={statusTarget.enabled ? "Disable user" : "Enable user"}
      danger={statusTarget.enabled}
      onConfirm={toggleEnabled}
      onClose={() => statusTarget = null}
    />
  {/if}
  {#if deleteTarget?.role === USER_ROLE.admin}
    <NameInputDialog
      open
      title={"Delete administrator " + deleteTarget.username + "?"}
      placeholder={"Type " + deleteTarget.username + " to confirm"}
      confirmLabel="Delete administrator"
      onConfirm={confirmRemoveUser}
      onClose={() => deleteTarget = null}
    />
  {:else if deleteTarget}
    <ConfirmDialog
      open
      title={"Delete " + deleteTarget.username + "?"}
      message="Their watch history, favorites, sessions and library access will be removed."
      confirmLabel="Delete user"
      danger
      onConfirm={() => confirmRemoveUser()}
      onClose={() => deleteTarget = null}
    />
  {/if}
{/if}
