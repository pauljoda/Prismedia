<script lang="ts">
  import { MonitorSmartphone, RefreshCw } from "@lucide/svelte";
  import { Badge, Button, Panel } from "@prismedia/ui-svelte";
  import { fetchOwnSessions, revokeSession, saveDeviceCleanup } from "$lib/api/auth";
  import DeviceCleanup from "./DeviceCleanup.svelte";
  import type { UserSessionResponse, UserSessionsResponse, DeviceCleanupSettings } from "$lib/api/generated/model";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";

  let { refresh }: { refresh: number } = $props();
  let sessions = $state<UserSessionResponse[]>([]);
  let loading = $state(true);
  let unavailable = $state(false);
  let target = $state<UserSessionResponse | null>(null);
  let message = $state("");
  let cleanup = $state<DeviceCleanupSettings>();
  let saving = $state(false);
  let generation = 0;

  function apply({ items, deviceCleanup }: UserSessionsResponse) {
    cleanup = deviceCleanup;
    sessions = [...items].sort((a, b) =>
      Number(b.isCurrent) - Number(a.isCurrent) || Date.parse(b.lastSeenAt) - Date.parse(a.lastSeenAt));
  }

  async function save(settings: DeviceCleanupSettings) {
    const request = generation;
    saving = true;
    message = "";
    try {
      const response = await saveDeviceCleanup(settings);
      if (generation !== request) return;
      apply(response);
      message = "Device settings saved.";
    } finally {
      saving = false;
    }
  }

  $effect(() => {
    void refresh;
    // Changing the password invalidates every other session.
    sessions = [];
    target = null;
    void load();
    return () => { generation++; };
  });

  async function load() {
    const request = ++generation;
    loading = true;
    unavailable = false;
    message = "";
    try {
      const response = await fetchOwnSessions();
      if (request === generation) apply(response);
    } catch {
      if (request === generation) unavailable = true;
    } finally {
      if (request === generation) loading = false;
    }
  }

  function device(item: UserSessionResponse) {
    return item.deviceName || item.client || "Unknown device";
  }

  async function signOut() {
    if (!target) return;
    const item = target;
    await revokeSession(item.id);
    if (item.isCurrent) {
      window.location.replace("/login");
      return;
    }
    sessions = sessions.filter(session => session.id !== item.id);
    message = device(item) + " signed out.";
  }
</script>

<section class="min-w-0 space-y-2.5">
  <h2 class="text-kicker text-text-secondary">Signed-in devices</h2>
  <Panel class="px-4">
    {#if unavailable}
      <StatePlaceholder icon={MonitorSmartphone} title="Couldn’t load devices">
        <Button variant="secondary" size="sm" onclick={() => void load()}><RefreshCw />Retry</Button>
      </StatePlaceholder>
    {:else if loading}
      <StatePlaceholder icon={MonitorSmartphone} title="Loading devices" busy />
    {:else}
      <div class="divide-y divide-border-subtle">
        {#if cleanup}
          {#key cleanup}
            <DeviceCleanup settings={cleanup} {saving} {save} />
          {/key}
        {/if}
        {#each sessions as item (item.id)}
          {@const details = [item.deviceName && item.client !== item.deviceName && item.client, item.applicationVersion].filter(Boolean).join(" · ")}
          <div class="flex items-center gap-3 py-4">
            <MonitorSmartphone class="size-4 shrink-0 text-text-muted" aria-hidden="true" />
            <div class="min-w-0 flex-1 space-y-1 [overflow-wrap:anywhere]">
              <div class="flex flex-wrap items-center gap-1.5 text-sm font-medium">
                <span>{device(item)}</span>
                {#if item.isCurrent}<Badge>This device</Badge>{/if}
              </div>
              {#if details}<p class="text-xs text-text-secondary">{details}</p>{/if}
              <p class="text-xs leading-relaxed text-text-muted">Last active <time datetime={item.lastSeenAt}>{new Date(item.lastSeenAt).toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" })}</time></p>
            </div>
            <Button variant="secondary" size="sm" disabled={saving} aria-label={"Sign out " + device(item)} onclick={() => target = item}>Sign out</Button>
          </div>
        {:else}
          <p class="py-4 text-sm text-text-muted">No active sessions found.</p>
        {/each}
      </div>
      {#if message}<p role="status" class="pb-3 text-xs text-status-success-text [overflow-wrap:anywhere]">{message}</p>{/if}
    {/if}
  </Panel>
</section>

{#if target}
  <ConfirmDialog
    open
    title={target.isCurrent ? "Sign out of this browser?" : "Sign out " + device(target) + "?"}
    message={target.isCurrent ? "You’ll return to the sign-in screen." : "This session will end. The device will need to sign in again."}
    confirmLabel="Sign out"
    onConfirm={signOut}
    onClose={() => target = null}
  />
{/if}
