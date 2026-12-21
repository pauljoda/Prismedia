<script lang="ts">
  import { onMount } from "svelte";
  import { Button, Panel } from "@prismedia/ui-svelte";
  import { TextField } from "$lib/components/forms";
  import type { AssistantConsumption, AssistantLimits, AssistantUsageReport } from "$lib/api/generated/model";
  import { getAssistantUsage, saveAssistantLimits } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { formatUsd, formatTokens } from "./assistant-models";

  let report = $state.raw<AssistantUsageReport | null>(null);
  let limits = $state<AssistantLimits | null>(null);
  let busy = $state(false);
  let error = $state("");
  let saved = $state(false);
  const fields: { key: keyof AssistantLimits; label: string; money?: boolean }[] = [
    { key: "dailyCalls", label: "Calls per day" },
    { key: "monthlyCalls", label: "Calls per month" },
    { key: "dailyAutomationCalls", label: "Daily automation calls" },
    { key: "dailyUsd", label: "API dollars per day", money: true },
    { key: "monthlyUsd", label: "API dollars per month", money: true },
  ];
  async function refresh() {
    busy = true;
    error = "";
    try {
      report = unwrapGenerated<AssistantUsageReport>(await getAssistantUsage(), "Couldn’t read usage.");
    } catch { error = "Couldn’t refresh assistant usage."; }
    finally { busy = false; }
  }
  onMount(() => { void refresh(); });
  async function save(event: SubmitEvent) {
    event.preventDefault();
    if (!limits || busy || !report) return;
    busy = true;
    error = "";
    try {
      unwrapGenerated(await saveAssistantLimits(limits), "Couldn’t save limits.", [204]);
      report = { ...report, limits: { ...limits } };
      limits = null;
      saved = true;
    } catch { error = "Couldn’t save limits. Check your values and try again."; }
    finally { busy = false; }
  }
</script>

{#snippet total(usage: AssistantConsumption)}
  <span class="text-sm tabular-nums">{usage.calls} calls · {formatTokens(Number(usage.inputTokens))} in · {formatTokens(Number(usage.outputTokens))} out</span>
  <span class="text-xs text-text-secondary">
    {#if Number(usage.calls) > Number(usage.planCalls) + Number(usage.unpricedCalls)}{formatUsd(Number(usage.estimatedUsd))} API{/if}
    {#if Number(usage.planCalls)} {usage.planCalls} on plan{/if}
    {#if Number(usage.unpricedCalls)} {usage.unpricedCalls} unpriced{/if}
  </span>
{/snippet}

<section class="space-y-2.5" id="assistant-usage">
  <div class="flex items-center justify-between">
    <h2 class="text-kicker text-text-secondary">Usage and limits</h2>
    <Button size="xs" variant="ghost" disabled={busy || !!limits} onclick={refresh}>Refresh</Button>
  </div>
  <Panel class="divide-y divide-border-subtle px-4">
    {#if report}
      <div class="grid gap-4 py-3 sm:grid-cols-2">
        {#each [["Today", report.today], ["This month", report.month]] as [label, usage]}
          <div class="flex flex-col gap-1">
            <span class="text-xs text-text-muted">{label}</span>
            {@render total(usage as AssistantConsumption)}
          </div>
        {/each}
      </div>
      {#if report.groups.length}
        <details class="py-3 text-sm">
          <summary class="cursor-pointer">By connection and model · {report.today.automationCalls} automation calls today</summary>
          <div class="mt-2 divide-y divide-border-subtle">
            {#each report.groups as group}
              <div class="flex flex-wrap items-center justify-between gap-2 py-2">
                <div class="min-w-0 [overflow-wrap:anywhere]">{group.model}
                  <p class="text-xs text-text-muted">{group.connection} · {group.role}</p>
                </div>
                <div class="flex flex-col sm:text-right">{@render total(group.usage)}</div>
              </div>
            {/each}
          </div>
        </details>
      {/if}
      {#if limits}
        <form class="space-y-3 py-3" onsubmit={save}>
          <div class="grid gap-3 sm:grid-cols-2">
            {#each fields as field}
              <TextField type="number" min={0} step={field.money ? "any" : 1} disabled={busy}
                label={field.label} placeholder="Unlimited" value={String(limits[field.key] ?? "")}
                onChange={value => { if (limits) limits[field.key] = value === "" ? null : Number(value); }} />
            {/each}
          </div>
          <p class="text-xs text-text-secondary">Leave blank for unlimited. Zero blocks new calls. Call limits include plans, retries and tool follow-ups. Automation includes background and Vision calls.</p>
          <p class="text-xs text-text-secondary">A dollar limit blocks models without a known price, including local servers. It excludes plan usage. Calls already underway may exceed the estimate.</p>
          <div class="flex justify-end gap-2">
            <Button variant="ghost" size="sm" disabled={busy} onclick={() => { limits = null; error = ""; }}>Cancel</Button>
            <Button type="submit" size="sm" disabled={busy}>Save limits</Button>
          </div>
        </form>
      {:else}
        <div class="flex flex-wrap items-center justify-between gap-2 py-3">
          <div class="flex flex-col gap-1 text-sm">
            {#each fields.filter(field => report?.limits[field.key] != null) as field}
              <span>{field.label} · {field.money ? formatUsd(Number(report.limits[field.key])) : report.limits[field.key]}</span>
            {:else}
              <span>No server limits</span>
            {/each}
            {#if saved}<span role="status" class="text-xs text-text-muted">Limits saved</span>{/if}
          </div>
          <Button size="sm" variant="secondary" disabled={busy} onclick={() => { if (report) limits = { ...report.limits }; saved = false; }}>Edit limits</Button>
        </div>
      {/if}
      <p class="py-3 text-xs text-text-muted">Server totals reset at midnight UTC. Costs use reported tokens and available rates. Unpriced calls and ChatGPT plan usage are excluded from the estimate.</p>
    {:else if busy}
      <p class="py-3 text-sm text-text-secondary">Reading usage…</p>
    {/if}
    {#if error}<p class="py-3 text-sm text-error-text" role="alert">{error}</p>{/if}
  </Panel>
</section>
