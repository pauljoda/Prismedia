<script lang="ts">
  import { onMount, untrack } from "svelte";
  import { ArrowUpRight, Check, ChevronDown, CircleAlert, ListChecks, Pause, Play, RefreshCw, Square } from "@lucide/svelte";
  import { Button, Popover, cn } from "@prismedia/ui-svelte";
  import { ASSISTANT_RUN_STATUS as Status } from "$lib/api/generated/codes";
  import type { AssistantTaskView } from "$lib/api/generated/model";
  import { listAssistantTasks, pauseAssistantRun, resumeAssistantRun, cancelAssistantRun } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { chatSpend, isRunActive, TOOL_LABELS } from "$lib/assistant/assistant-messages";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import { CHATGPT_USAGE } from "$lib/components/settings/assistant/assistant-providers";
  import { formatTokens, formatUsd } from "$lib/components/settings/assistant/assistant-models";

  let { onmemory }: { onmemory?: () => void } = $props();
  const assistant = useAssistantSession();
  const labels: Record<string, string> = {
    [Status.queued]: "Queued", [Status.running]: "Running", [Status.pausing]: "Pausing", [Status.paused]: "Paused",
    [Status.completed]: "Complete", [Status.cancelled]: "Stopped", [Status.failed]: "Failed", [Status.awaitingApproval]: "Needs approval",
  };
  let tasks = $state.raw<AssistantTaskView[]>([]);
  const stateKey = "prismedia-assistant-task-view";
  let expanded = $state<string | null>(null);
  let open = $state(false);
  let mounted = $state(false);
  $effect(() => {
    if (!mounted) return;
    try {
      if (open) sessionStorage.setItem(stateKey, expanded ?? "");
      else sessionStorage.removeItem(stateKey);
    } catch { /* The view also works without tab storage. */ }
  });
  let pending = $state<string | null>(null);
  let error = $state("");
  let loaded = $state(false);
  let now = $state(Date.now());
  let request = 0;
  const active = $derived(tasks.filter(task => isRunActive(task.status)));
  const paused = $derived(tasks.filter(task => task.status === Status.paused));
  const waiting = $derived(tasks.reduce((sum, task) => sum + Number(task.pendingApprovals), 0));
  const spend = $derived(chatSpend(assistant.chat.messages));
  const total = $derived(spend.usesChatGptPlan && !spend.knownUsd ? `${formatTokens(spend.inputTokens + spend.outputTokens)} tokens` : spend.incomplete && !spend.knownUsd ? "Cost unavailable"
    : `≈${formatUsd(spend.knownUsd)}${spend.incomplete ? " partial" : ""}`);

  async function refresh() {
    const version = ++request;
    try {
      const result = unwrapGenerated<AssistantTaskView[]>(await listAssistantTasks(assistant.visibility), "Couldn’t read tasks.");
      if (version !== request) return;
      tasks = result;
      loaded = true;
      now = Date.now();
      error = "";
    } catch {
      if (version === request) error = "Couldn’t refresh tasks. Try again.";
    }
  }

  $effect(() => {
    void assistant.taskRevision;
    void assistant.busy;
    void assistant.conversationId;
    void open;
    untrack(() => void refresh());
  });

  onMount(() => {
    try {
      const saved = sessionStorage.getItem(stateKey);
      open = saved !== null;
      expanded = saved || null;
    } catch { /* Keep the view collapsed. */ }
    if (new URLSearchParams(window.location.search).has("tasks")) open = true;
    mounted = true;
    const interval = window.setInterval(() => {
      if (!document.hidden && (open || active.length || assistant.busy)) void refresh();
    }, 4000);
    return () => { request++; window.clearInterval(interval); };
  });

  async function change(task: AssistantTaskView, action: typeof pauseAssistantRun | typeof resumeAssistantRun | typeof cancelAssistantRun) {
    if (pending) return;
    pending = task.runId;
    try {
      const result = action === resumeAssistantRun
        ? await resumeAssistantRun(task.runId, assistant.visibility) : await action(task.runId);
      await refresh();
      unwrapGenerated(result, "The task changed. Review its current status.", [204]);
      if (task.conversationId === assistant.conversationId && !assistant.busy) await assistant.openConversation(task.conversationId);
    } catch (reason) {
      error = reason instanceof Error ? reason.message : "Couldn’t change this task.";
    } finally {
      pending = null;
    }
  }

  function duration(start: string, end: string | null) {
    const seconds = Math.max(0, Math.floor(((end ? Date.parse(end) : now) - Date.parse(start)) / 1000));
    return seconds < 60 ? `${seconds}s` : seconds < 3600 ? `${Math.floor(seconds / 60)}m ${seconds % 60}s` : `${Math.floor(seconds / 3600)}h ${Math.floor(seconds / 60) % 60}m`;
  }
</script>

<div class="flex shrink-0 items-center justify-between gap-2 border-b border-border-subtle px-2 py-1">
  <Button variant="ghost" size="xs" class="min-w-0 justify-start gap-1.5 text-text-secondary" aria-expanded={open}
    onclick={() => {
      open = !open;
      if (open) expanded = [...active, ...paused].find(task => task.runId === assistant.activeRunId)?.runId
        ?? active[0]?.runId ?? paused[0]?.runId ?? assistant.activeRunId;
    }}>
    <ListChecks class="size-4 shrink-0" />Tasks
    <span class="truncate font-normal text-text-muted" aria-live="polite">
      {[active.length && `${active.length} active`, paused.length && `${paused.length} paused`, waiting && `${waiting} to review`].filter(Boolean).join(" · ")}
    </span>
    <ChevronDown class={cn("size-3 shrink-0", open && "rotate-180")} />
  </Button>
  {#if onmemory}
    <Button size="xs" variant="ghost" class="ml-auto shrink-0 text-text-secondary" onclick={onmemory}>Memory</Button>
  {/if}
  {#if assistant.chat.messages.length}
    <Popover.Root>
      <Popover.Trigger>
        {#snippet child({ props })}
          <Button {...props} size="xs" variant="ghost" class="gap-1 tabular-nums text-mono-sm font-normal text-text-muted" aria-label={`Chat usage, ${total}`}>
            {total}<ChevronDown class="size-3" />
          </Button>
        {/snippet}
      </Popover.Trigger>
      <Popover.Content align="end" aria-label="Chat usage" class="gap-2 text-xs text-text-secondary">
        <h3 class="font-heading text-sm font-semibold text-text-primary">This chat · {total}</h3>
        <p class="tabular-nums">{#if spend.modelCalls != null}{spend.modelCalls} model calls · {/if}{spend.inputTokens.toLocaleString()} input · {spend.outputTokens.toLocaleString()} output tokens</p>
        {#if spend.usesChatGptPlan}
          {#if spend.planTokens != null}
            <p class="tabular-nums">{spend.planTokens.toLocaleString()} tokens via ChatGPT</p>
          {/if}
          <p>ChatGPT requests count toward your plan or credits and are excluded from dollar estimates.
            <a href={CHATGPT_USAGE} target="_blank" rel="noopener noreferrer" class="underline underline-offset-4">Manage usage</a></p>
        {/if}
        {#if !spend.usesChatGptPlan || spend.knownUsd}
          <p>Estimated in USD from reported usage and model rates, including retries. Discounts, caching and other charges may change the bill.</p>
        {/if}
        {#if spend.incomplete}<p>Some prices or token counts are missing. Only known costs are included.</p>{/if}
      </Popover.Content>
    </Popover.Root>
  {/if}
</div>

{#if open}
  <section aria-label="Assistant tasks" class="flex max-h-[40%] min-h-0 flex-col border-b border-border-default bg-surface-1">
    <div class="flex shrink-0 items-center justify-between border-b border-border-subtle px-3 py-2">
      <h3 class="font-heading text-sm font-semibold">Tasks across chats</h3>
      <Button variant="ghost" size="icon-sm" aria-label="Refresh tasks" onclick={() => void refresh()}><RefreshCw class="size-3.5" /></Button>
    </div>
    {#if error}<p role="alert" class="p-3 text-xs text-error-text">{error}</p>{/if}
    <div class="min-h-0 divide-y divide-border-subtle overflow-y-auto overscroll-contain [scrollbar-width:thin]">
      {#each tasks as task (task.runId)}
        {@const live = isRunActive(task.status)}
        {@const details = expanded === task.runId}
        {@const last = task.steps.at(-1)}
        <div class={cn("px-2 py-1.5", details && "bg-surface-2")}>
          <Button variant="ghost" class="h-auto w-full justify-start gap-2 px-2 py-2 text-left"
            aria-expanded={details} onclick={() => (expanded = details ? null : task.runId)}>
            <ChevronDown class={cn("size-3.5 shrink-0 text-text-muted", !details && "-rotate-90")} />
            <span class="flex min-w-0 flex-1 flex-col gap-1">
              <span class={details ? "whitespace-pre-wrap [overflow-wrap:anywhere]" : "truncate"}>{task.prompt}</span>
              <span class="truncate text-xs font-normal text-text-muted">
                {task.steps.length} steps · {new Date(task.createdAt).toLocaleString([], { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" })}
                {#if task.completedAt} · {duration(task.createdAt, task.completedAt)} elapsed{/if}
              </span>
            </span>
            <span class="flex flex-col items-end gap-1 text-xs font-normal text-text-secondary">
              {labels[task.status]}
              {#if Number(task.pendingApprovals)}<span>{task.pendingApprovals} to review</span>{/if}
            </span>
          </Button>
          {#if details}
            <div class="flex flex-col gap-2 px-2 pb-2 text-xs text-text-secondary">
              {#if task.title !== task.prompt}<p class="truncate font-medium text-text-primary">{task.title}</p>{/if}
              <p class="leading-5">{task.modelCalls} / {task.maxModelCalls} model calls · {task.steps.length} / {task.maxToolCalls} tools<br />
                Limits of {task.maxMinutes} active minutes and {formatTokens(Number(task.maxTokens))} reported tokens</p>
              <div class="flex flex-wrap items-center gap-1">
                <Button variant="secondary" size="xs" onclick={() => { void assistant.openConversation(task.conversationId); }}>
                  {Number(task.pendingApprovals) ? "Review in chat" : "Open chat"}<ArrowUpRight class="size-3.5" />
                </Button>
                {#if task.status === Status.paused}
                  <Button size="xs" disabled={!!pending} onclick={() => void change(task, resumeAssistantRun)}><Play class="size-3" />Resume</Button>
                {:else if live && task.status !== Status.pausing}
                  <Button variant="outline" size="xs" disabled={!!pending} onclick={() => void change(task, pauseAssistantRun)}><Pause class="size-3" />Pause</Button>
                {/if}
                {#if live || task.status === Status.paused}
                  <Button variant="ghost" size="xs" disabled={!!pending} onclick={() => void change(task, cancelAssistantRun)}><Square class="size-3" />Stop</Button>
                {/if}
              </div>
              {#if task.steps.length}
                <ol class="flex flex-col gap-1.5 border-l border-border-default pl-3">
                  {#each task.steps as step, index (index)}
                    <li class="flex items-start gap-2">
                      {#if step.failed || (!step.finishedAt && !live)}<CircleAlert class="size-3.5 shrink-0" />
                      {:else if step.finishedAt}<Check class="size-3.5 shrink-0" />
                      {:else}<RefreshCw class="size-3.5 shrink-0 motion-safe:animate-spin" />{/if}
                      <span class="flex-1">{TOOL_LABELS[step.tool] ?? step.tool.replaceAll("_", " ")}
                        {step.failed ? " · Failed" : !step.finishedAt ? live ? " · Working" : " · Interrupted" : ""}</span>
                      {#if step.finishedAt || live}<span class="tabular-nums text-text-muted">{duration(step.startedAt, step.finishedAt)}</span>{/if}
                    </li>
                  {/each}
                </ol>
              {/if}
              {#if task.status === Status.pausing}
                <p>Pausing after the current step. A final reply can still finish.</p>
              {:else if task.status === Status.paused}
                <p>Resume with the remaining budget. The assistant may need to check evidence again.</p>
              {:else if task.status === Status.running && (!last || last.finishedAt)}
                <p>Waiting for the next model response…</p>
              {/if}
            </div>
          {/if}
        </div>
      {:else}
        <p class="p-4 text-sm text-text-muted">{loaded ? "Send a message to start a task. You can switch chats while it works." : "Loading tasks…"}</p>
      {/each}
    </div>
  </section>
{/if}
