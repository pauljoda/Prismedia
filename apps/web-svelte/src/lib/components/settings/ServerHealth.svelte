<script lang="ts">
  import { onMount } from "svelte";
  import { Activity, ArrowUpRight, Check, ChevronRight, Copy, RefreshCw } from "@lucide/svelte";
  import { Button, Panel, StatusLed, cn } from "@prismedia/ui-svelte";
  import { healthChecks, supportSummary, type HealthReading } from "$lib/settings/server-health";

  let { compact = false, onReadiness }: { compact?: boolean; onReadiness?: (ready: boolean, warnings: string[]) => void } = $props();
  const pending: HealthReading = { label: "Checking…", detail: "", led: "idle" };
  const unavailable: HealthReading = { label: "Unavailable", detail: "Refresh to try again", led: "warning" };
  let readings = $state<HealthReading[]>(healthChecks.map(() => pending));
  let checked = $state<Date | null>(null);
  let checking = $state(false);
  let copied = $state(false);
  let manualCopy = $state("");
  let stale = $state(false);
  const issues = $derived(readings.filter(row => row.led === "error" || row.led === "warning"));
  let controller: AbortController | undefined;
  let expiry: ReturnType<typeof setTimeout>;
  let feedback: ReturnType<typeof setTimeout>;

  export async function refreshIfStale() {
    if (stale || !checked || Date.now() - checked.getTime() >= 60_000) await refresh();
  }

  async function refresh() {
    if (checking) return;
    clearTimeout(expiry);
    checking = true;
    onReadiness?.(false, []);
    copied = stale = false;
    manualCopy = "";
    readings = healthChecks.map(() => pending);
    const request = new AbortController();
    controller = request;
    const signal = AbortSignal.any([request.signal, AbortSignal.timeout(12_000)]);
    await Promise.all(healthChecks.map(async (check, index) => {
      const result = await check.read(signal).catch(() => check.required
        ? { ...unavailable, blocksMaintenance: true, maintenanceWarning: check.title + " status unavailable. Refresh before queuing work." }
        : unavailable);
      if (!request.signal.aborted) readings[index] = result;
    }));
    if (request.signal.aborted) return;
    onReadiness?.(!readings.some(row => row.blocksMaintenance), readings.flatMap(row => row.maintenanceWarning ? [row.maintenanceWarning] : []));
    checked = new Date();
    checking = false;
    expiry = setTimeout(() => { stale = true; }, 60_000);
  }

  onMount(() => {
    void refresh();
    return () => {
      controller?.abort();
      clearTimeout(expiry);
      clearTimeout(feedback);
    };
  });

  async function copySummary() {
    if (!checked) return;
    const text = supportSummary(readings, checked);
    try {
      await navigator.clipboard.writeText(text);
      copied = true;
      clearTimeout(feedback);
      feedback = setTimeout(() => { copied = false; }, 2500);
    } catch {
      manualCopy = text;
    }
  }
</script>

{#if compact}
  <a href="/settings/diagnostics"
    class="flex items-center gap-3 rounded-lg border border-border-subtle bg-surface-1 px-4 py-3 transition-colors hover:bg-surface-2">
    <Activity class="size-5 shrink-0 text-text-secondary" />
    <div class="flex min-w-0 flex-1 flex-wrap items-center justify-between gap-x-6 gap-y-1">
      <span class="font-heading text-sm font-semibold">Server health</span>
      <span class="flex min-h-5 basis-full flex-wrap items-center gap-x-4 gap-y-1 text-xs text-text-secondary sm:basis-auto">
        {#if checking}
          Checking services…
        {:else if stale}
          Open to refresh
        {:else if issues.length}
          {#each readings as row, i}
            {#if issues.includes(row)}
              <span class="flex items-center gap-2"><StatusLed status={row.led} size="sm" />{healthChecks[i].title} · {row.label}</span>
            {/if}
          {/each}
        {:else}
          <span class="flex items-center gap-2"><StatusLed status={readings[0].led} size="sm" />{readings[0].detail}</span>
          <span class="flex items-center gap-2"><StatusLed status={readings[1].led} size="sm" />Worker online</span>
        {/if}
      </span>
    </div>
    <ChevronRight class="size-4 shrink-0 text-text-muted" />
  </a>
{:else}
  <Panel aria-label="Server health" aria-busy={checking}>
    <div class="flex flex-wrap items-center justify-between gap-3 border-b border-border-subtle px-4 py-3">
      <div>
        <h2 class="font-heading text-base font-semibold">Server health</h2>
        <p class="mt-1 text-xs text-text-muted" role="status">
          {#if checking || !checked}Checking services…
          {:else}
            {stale ? "Last checked" : "Checked"} {checked.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" })}
            {#if stale} · Refresh for current status{/if}
          {/if}
        </p>
      </div>
      <div class="flex items-center gap-2">
        <Button variant="secondary" size="sm" disabled={!checked || checking} onclick={copySummary}>
          {#if copied}<Check />Copied{:else}<Copy />Copy summary{/if}
        </Button>
        <Button variant="secondary" size="icon-sm" aria-label="Refresh health" title="Refresh health" disabled={checking} onclick={refresh}>
          <RefreshCw class={cn(checking && "motion-safe:animate-spin")} />
        </Button>
      </div>
    </div>
    {#if manualCopy}
      <div class="space-y-2 border-b border-border-subtle p-4 text-sm" role="status">
        <p>Select and copy this summary.</p>
        <pre class="select-all tabular-nums text-xs whitespace-pre-wrap">{manualCopy}</pre>
      </div>
    {/if}
    <div class="divide-y divide-border-subtle">
      {#each healthChecks as check, i}
        {@const row = readings[i]}
        {#snippet content()}
          <div class="min-w-0 flex-1">
            <p class="font-medium">{check.title}</p>
            {#if row.detail}<p class="mt-1 text-xs text-text-muted">{row.detail}</p>{/if}
          </div>
          <span class={cn("flex items-center gap-2 text-xs font-medium",
            row.led === "error" ? "text-error-text" : row.led === "warning" ? "text-warning-text" : "text-text-secondary")}>
            <StatusLed status={row.led} size="sm" />{row.label}
          </span>
          {#if check.href}
            <ArrowUpRight class="size-4 shrink-0 text-text-muted" />
          {:else}
            <span class="size-4 shrink-0"></span>
          {/if}
        {/snippet}
        {#if check.href}
          <a href={check.href} class="flex items-center gap-3 px-4 py-3 text-sm hover:bg-surface-2">{@render content()}</a>
        {:else}
          <div class="flex items-center gap-3 px-4 py-3 text-sm">{@render content()}</div>
        {/if}
      {/each}
    </div>
  </Panel>
{/if}
