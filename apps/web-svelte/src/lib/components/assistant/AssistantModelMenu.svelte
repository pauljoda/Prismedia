<!--
  Chooses the model for the conversation's next messages, from the models an administrator offers,
  and its reasoning effort when the model takes one.
-->
<script lang="ts">
  import { Check, ChevronDown } from "@lucide/svelte";
  import { Button, DropdownMenu, cn } from "@prismedia/ui-svelte";
  import type { AssistantChatModelOption } from "$lib/api/generated/model";
  import { ASSISTANT_REASONING_EFFORT } from "$lib/api/generated/codes";
  import { modelKey, useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import { formatTokens, formatUsd } from "$lib/components/settings/assistant/assistant-models";

  interface Props {
    disabled?: boolean;
    class?: string;
  }

  let { disabled = false, class: className }: Props = $props();

  const assistant = useAssistantSession();
  const EFFORT_LABELS: Record<string, string> = {
    [ASSISTANT_REASONING_EFFORT.low]: "Low",
    [ASSISTANT_REASONING_EFFORT.medium]: "Medium",
    [ASSISTANT_REASONING_EFFORT.high]: "High",
  };

  const options = $derived(assistant.models?.options ?? []);
  const selected = $derived(assistant.selectedModel);
  const effort = $derived(assistant.selectedEffort);

  function shortName(option: AssistantChatModelOption) {
    const colon = option.name.indexOf(": ");
    return colon > 0 ? option.name.slice(colon + 2) : option.name;
  }

  function detail(option: AssistantChatModelOption) {
    const parts = [option.providerName];
    if (option.contextLength) parts.push(`${formatTokens(Number(option.contextLength))} context`);
    const prompt = option.promptPricePerMillion == null ? null : Number(option.promptPricePerMillion);
    const completion = option.completionPricePerMillion == null ? null : Number(option.completionPricePerMillion);
    if (prompt === 0 && completion === 0) parts.push("Free");
    else if (prompt != null && completion != null) parts.push(`${formatUsd(prompt)} / ${formatUsd(completion)}`);
    return parts.join(" · ");
  }
</script>

{#if options.length > 0 && selected}
  <DropdownMenu.Root onOpenChange={(open) => open && void assistant.refreshModels()}>
    <DropdownMenu.Trigger {disabled}>
      {#snippet child({ props })}
        <Button {...props} variant="ghost" size="xs" class={cn("h-7 min-w-0 gap-1 px-2 font-mono text-mono-sm text-text-muted", className)}
          aria-label={`Model: ${selected.name}${effort ? `, ${EFFORT_LABELS[effort] ?? effort} reasoning` : ""}`}>
          <span class="truncate">{shortName(selected)}</span>
          {#if effort}<span class="shrink-0 text-text-disabled">· {EFFORT_LABELS[effort] ?? effort}</span>{/if}
          <ChevronDown class="size-3 shrink-0" />
        </Button>
      {/snippet}
    </DropdownMenu.Trigger>
    <DropdownMenu.Content align="start" side="top" class="w-80 max-w-[calc(100vw-1rem)]">
      <DropdownMenu.Label class="text-mono-sm text-text-muted">Model</DropdownMenu.Label>
      {#each options as option (modelKey(option))}
        {@const active = modelKey(option) === modelKey(selected)}
        <DropdownMenu.Item class="flex items-start gap-2" onSelect={() => assistant.choose(option, active ? effort : null)}>
          <Check class={cn("mt-0.5 size-3.5 shrink-0", !active && "invisible")} />
          <span class="flex min-w-0 flex-col gap-0.5">
            <span class="truncate text-sm text-text-primary">{shortName(option)}{option.isDefault ? " · Default" : ""}</span>
            <span class="truncate font-mono text-mono-sm text-text-muted">{detail(option)}</span>
          </span>
        </DropdownMenu.Item>
      {/each}
      {#if selected.reasoningEfforts.length}
        <DropdownMenu.Separator />
        <DropdownMenu.Label class="text-mono-sm text-text-muted">Reasoning</DropdownMenu.Label>
        <DropdownMenu.Item class="flex items-center gap-2" onSelect={() => assistant.choose(selected, null)}>
          <Check class={cn("size-3.5", effort !== null && "invisible")} />Model default
        </DropdownMenu.Item>
        {#each selected.reasoningEfforts as code (code)}
          <DropdownMenu.Item class="flex items-center gap-2" onSelect={() => assistant.choose(selected, code)}>
            <Check class={cn("size-3.5", effort !== code && "invisible")} />{EFFORT_LABELS[code] ?? code}
          </DropdownMenu.Item>
        {/each}
      {/if}
    </DropdownMenu.Content>
  </DropdownMenu.Root>
{/if}
