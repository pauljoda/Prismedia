<!--
  The steps behind one stretch of a reply, folded into a single line: the step running now (or
  the last one), and how many there were. Opening it lists every step with what it searched for.
-->
<script lang="ts" module>
  import type { AssistantToolView } from "$lib/assistant/assistant-messages";

  export interface AssistantStepView {
    view: AssistantToolView;
    label: string;
    detail?: string;
    /** Search terms or the query, shown as chips when the step is opened. */
    terms: string[];
  }
</script>

<script lang="ts">
  import { Check, ChevronRight, CircleAlert, LoaderCircle } from "@lucide/svelte";
  import { Ai, Collapsible, cn } from "@prismedia/ui-svelte";

  interface Props {
    steps: AssistantStepView[];
  }

  let { steps }: Props = $props();
  let open = $state(false);

  const running = $derived(steps.find((step) => step.view.state === "running") ?? null);
  const failed = $derived(steps.filter((step) => step.view.state === "error").length);
  const headline = $derived(running ?? steps.at(-1)!);
</script>

<Collapsible.Root bind:open class="text-mono-sm">
  <Collapsible.Trigger
    class="group flex w-full min-w-0 items-center gap-2 rounded-xs py-1 text-left text-text-muted transition-colors duration-fast hover:text-text-primary focus-visible:shadow-focus-accent focus-visible:outline-none"
  >
    {#if running}
      <LoaderCircle class="size-3.5 shrink-0 animate-spin text-text-secondary motion-reduce:animate-none" aria-hidden="true" />
      <span class="sr-only">Running:</span>
    {:else if failed}
      <CircleAlert class="size-3.5 shrink-0 text-error-text" aria-hidden="true" />
    {:else}
      <Check class="size-3.5 shrink-0" aria-hidden="true" />
    {/if}
    <span class={cn("min-w-0 truncate", running && "assistant-working-text")}>{headline.label}</span>
    {#if !running && headline.view.state === "done" && headline.detail}<span class="shrink-0 text-text-disabled">{headline.detail}</span>{/if}
    {#if steps.length > 1}
      <span class="shrink-0 rounded-xs border border-border-subtle px-1 text-[0.65rem] text-text-disabled">{steps.length} steps</span>
    {/if}
    <ChevronRight class="ml-auto size-3.5 shrink-0 transition-transform duration-fast group-data-[state=open]:rotate-90" aria-hidden="true" />
  </Collapsible.Trigger>
  <Collapsible.Content class="mt-1 ml-1.5 flex flex-col gap-0.5 border-l border-border-subtle pl-3">
    {#each steps as step (step.view.id)}
      <Ai.ToolStep label={step.label} status={step.view.state} detail={step.view.state === "error" ? undefined : step.detail}>
        {#snippet children()}
          <div class="flex flex-col gap-1.5 pb-1.5">
            {#if step.terms.length}
              <div class="flex flex-wrap gap-1">
                {#each step.terms as term, index (`${term}-${index}`)}
                  <span class="rounded-xs border border-border-subtle bg-surface-2 px-1.5 py-0.5 text-text-secondary">{term}</span>
                {/each}
              </div>
            {/if}
            {#if step.view.state === "error" && step.view.errorText}
              <p class="text-error-text">{step.view.errorText}</p>
            {/if}
          </div>
        {/snippet}
      </Ai.ToolStep>
    {/each}
  </Collapsible.Content>
</Collapsible.Root>
