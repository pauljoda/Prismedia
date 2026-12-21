<script lang="ts">
  import { onMount } from "svelte";
  import { Button, Panel, ChoiceGroup, Meter } from "@prismedia/ui-svelte";
  import { TextField } from "$lib/components/forms";
  import type { AssistantConsumption, AssistantLimits, AssistantUsageReport } from "$lib/api/generated/model";
  import { getAssistantUsage, saveAssistantLimits } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { formatUsd, formatTokens } from "./assistant-models";

  import { ASSISTANT_USAGE_PERIOD as Period, type AssistantUsagePeriodCode } from "$lib/api/generated/codes";
  import { CHATGPT_USAGE } from "./assistant-providers";
  import { workLabel } from "./usage-summary";

  let { showNsfw }: { showNsfw: boolean } = $props();
  const periods = [
    { value: Period.today, label: "Today" },
    { value: Period.week, label: "This week" },
    { value: Period.month, label: "This month" },
  ];
  let period = $state<AssistantUsagePeriodCode>(Period.week);
  let report = $state.raw<AssistantUsageReport | null>(null);
  const current = $derived(report?.[period]);
  const consumed = $derived({
    dailyCalls: report?.today.calls, monthlyCalls: report?.month.calls,
    dailyAutomationCalls: report?.today.automationCalls, dailyAutomationTokens: report?.today.automationTokens,
    weeklyPlanAutomationCalls: report?.week.planAutomationCalls,
    dailyUsd: report?.today.estimatedUsd, monthlyUsd: report?.month.estimatedUsd,
  });
  let limits = $state<AssistantLimits | null>(null);
  let busy = $state(false);
  let error = $state("");
  let saved = $state(false);
  const fields: { key: keyof AssistantLimits; label: string; money?: boolean }[] = [
    { key: "dailyCalls", label: "Calls per day" },
    { key: "monthlyCalls", label: "Calls per month" },
    { key: "dailyAutomationCalls", label: "Daily automation calls" },
    { key: "dailyAutomationTokens", label: "Daily automation tokens" },
    { key: "weeklyPlanAutomationCalls", label: "Weekly ChatGPT automation calls" },
    { key: "dailyUsd", label: "API dollars per day", money: true },
    { key: "monthlyUsd", label: "API dollars per month", money: true },
  ];
  async function refresh(next = period) {
    busy = true;
    error = "";
    try {
      report = unwrapGenerated<AssistantUsageReport>(await getAssistantUsage({ period: next, showNsfw }), "Couldn’t read usage.");
      period = next;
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
    <Button size="xs" variant="ghost" disabled={busy || !!limits} onclick={() => refresh()}>Refresh</Button>
  </div>
  <Panel class="divide-y divide-border-subtle px-4">
    {#if report && current}
      <div class="space-y-3 py-3" aria-busy={busy}>
        <ChoiceGroup type="single" ariaLabel="Usage period" size="sm" options={periods}
          value={period} disabled={busy || !!limits} onValueChange={value => void refresh(value)} />
        <div class="grid grid-cols-2 gap-3 tabular-nums sm:grid-cols-4">
          {#each [
            ["Model calls", Number(current.calls).toLocaleString()],
            ["Tokens", formatTokens(Number(current.inputTokens) + Number(current.outputTokens))],
            ["Automation calls", Number(current.automationCalls).toLocaleString()],
            ["Estimated API cost", Number(current.calls) > Number(current.planCalls) + Number(current.unpricedCalls) ? formatUsd(Number(current.estimatedUsd)) : "–"],
          ] as [label, value]}
            <div><p class="text-xs text-text-secondary">{label}</p><p class="font-heading text-lg">{value}</p></div>
          {/each}
        </div>
        {#if Number(current.missingUsageCalls)}
          <p class="text-xs text-text-muted">{current.missingUsageCalls} calls have no reported tokens yet. Totals may be partial.</p>
        {/if}
      </div>
      {#if Number(current.planCalls)}
        <div class="space-y-1 py-3 text-sm">
          <div class="flex flex-wrap items-center justify-between gap-2">
            <span>ChatGPT plan · {current.planCalls} calls · {formatTokens(Number(report.plan.tokens))} tokens</span>
            <a href={CHATGPT_USAGE} target="_blank" rel="noopener noreferrer" class="text-xs underline underline-offset-4">Manage usage</a>
          </div>
          <p class="text-xs text-text-secondary">Includes {current.planAutomationCalls} automation calls. Check ChatGPT for your remaining allowance, credits and app limit.</p>
          {#if Number(report.plan.comparedTokens)}
            <p class="text-xs text-text-muted">About {formatUsd(Number(report.plan.equivalentUsd))} for {formatTokens(Number(report.plan.comparedTokens))} matching tokens at
              <a href="https://developers.openai.com/api/docs/pricing" target="_blank" rel="noopener noreferrer" class="underline underline-offset-4">standard OpenAI API rates</a>
              (Dec 2026, uncached). This comparison is excluded from spending limits.</p>
          {/if}
        </div>
      {/if}
      {#if report.groups.length}
        <details class="py-3 text-sm" open>
          <summary class="cursor-pointer">By activity and model</summary>
          <div class="mt-2 divide-y divide-border-subtle">
            {#each report.groups as group}
              <div class="flex flex-wrap items-center justify-between gap-2 py-2">
                <div class="min-w-0 [overflow-wrap:anywhere]">{workLabel(group.work, group.role)}
                  <p class="text-xs text-text-secondary">{group.connection} · {group.model}</p>
                </div>
                <div class="flex flex-col sm:text-right">{@render total(group.usage)}</div>
              </div>
            {/each}
          </div>
        </details>
      {/if}
      {#if report.chats.length || report.automation.length}
        <details class="space-y-2 py-3 text-sm">
          <summary class="cursor-pointer">Top chats and automation</summary>
          <p class="text-xs text-text-muted">Ranked by estimated API cost, then tokens. Only your visible chats are listed.</p>
          {#if report.chats.length}
            <p class="text-xs text-text-secondary">Your chats</p>
            {#each report.chats as chat}
              <div class="flex flex-wrap justify-between gap-1">
                <a class="min-w-0 truncate hover:underline" href={`/assistant/${chat.conversationId}`}>{chat.title}</a>
                <span class="text-xs tabular-nums text-text-secondary">{chat.calls} calls · {formatTokens(Number(chat.tokens))} tokens{Number(chat.estimatedUsd) ? " · " + formatUsd(Number(chat.estimatedUsd)) : ""}</span>
              </div>
            {/each}
          {/if}
          {#if report.automation.length}
            <p class="pt-1 text-xs text-text-secondary">Automation calls</p>
            {#each report.automation as call}
              <div class="flex flex-wrap items-center justify-between gap-1">
                <div class="min-w-0 [overflow-wrap:anywhere]">{workLabel(call.work)}
                  <p class="text-xs text-text-muted">{call.model} · {new Date(call.at).toLocaleString()}</p>
                </div>
                <span class="text-xs tabular-nums text-text-secondary">{formatTokens(Number(call.tokens))} tokens · {call.plan ? "ChatGPT plan" : call.estimatedUsd == null ? "Unpriced" : formatUsd(Number(call.estimatedUsd))}</span>
              </div>
            {/each}
          {/if}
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
          <p class="text-xs text-text-secondary">Leave blank for unlimited. Zero blocks new calls. Call limits include plans, retries and tool follow-ups. Automation includes background and Vision calls. The daily token limit uses reported input and output. Calls in progress can exceed it.</p>
          <p class="text-xs text-text-secondary">A dollar limit blocks models without a known price, including local servers. It excludes plan usage. Calls already underway may exceed the estimate.</p>
          <div class="flex justify-end gap-2">
            <Button variant="ghost" size="sm" disabled={busy} onclick={() => { limits = null; error = ""; }}>Cancel</Button>
            <Button type="submit" size="sm" disabled={busy}>Save limits</Button>
          </div>
        </form>
      {:else}
        <div class="flex flex-wrap items-center justify-between gap-2 py-3">
          <div class="flex min-w-0 flex-1 flex-col gap-2 text-sm">
            {#each fields.filter(field => report?.limits[field.key] != null) as field}
              {@const used = Number(consumed[field.key] ?? 0)}
              {@const cap = Number(report.limits[field.key])}
              <Meter value={used} max={cap} label={field.label + " · " + (cap === 0 ? "Blocked" : field.money ? formatUsd(used) + " / " + formatUsd(cap) : used.toLocaleString() + " / " + cap.toLocaleString())} />
            {:else}
              <span>No server limits</span>
            {/each}
            {#if saved}<span role="status" class="text-xs text-text-muted">Limits saved</span>{/if}
          </div>
          <Button size="sm" variant="secondary" disabled={busy} onclick={() => { if (report) limits = { ...report.limits }; saved = false; }}>Edit limits</Button>
        </div>
      {/if}
      <p class="py-3 text-xs text-text-muted">Server totals use midnight UTC and weeks start on Monday. Local limits apply across all connections. Costs use reported tokens and available rates. Unpriced calls and ChatGPT plan usage are excluded from the estimate.</p>
    {:else if busy}
      <p class="py-3 text-sm text-text-secondary">Reading usage…</p>
    {/if}
    {#if error}<p class="py-3 text-sm text-error-text" role="alert">{error}</p>{/if}
  </Panel>
</section>
