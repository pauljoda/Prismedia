<!--
  Identity mark for an assistant connection: the lab's local icon when one exists (ChatGPT uses the
  OpenAI mark, Anthropic its own), otherwise a monogram tile from the connection name.
-->
<script lang="ts">
  import { cn } from "@prismedia/ui-svelte";
  import type { AssistantProviderView } from "$lib/api/generated/model";
  import { ASSISTANT_PROVIDER_KIND } from "$lib/api/generated/codes";
  import AssistantLabMark from "$lib/components/assistant/AssistantLabMark.svelte";
  import { modelLab, type ModelLab } from "./assistant-models";

  interface Props {
    /** The connection, or just its kind and name for a connection not yet added. */
    provider: Pick<AssistantProviderView, "kind" | "name">;
    size?: "sm" | "md";
    class?: string;
  }

  let { provider, size = "md", class: className }: Props = $props();

  const lab = $derived.by((): ModelLab => {
    if (provider.kind === ASSISTANT_PROVIDER_KIND.chatGpt) return { key: "openai", label: "OpenAI", monogram: "OA" };
    if (provider.kind === ASSISTANT_PROVIDER_KIND.anthropic) return { key: "anthropic", label: "Anthropic", monogram: "AN" };
    if (provider.kind === ASSISTANT_PROVIDER_KIND.openRouter) return { key: "openrouter", label: "OpenRouter", monogram: "OR" };
    return modelLab({ model: "", name: provider.name, providerName: provider.name });
  });
</script>

<span aria-hidden="true" class={cn("grid shrink-0 place-items-center rounded-sm border border-border-subtle bg-surface-2",
  size === "sm" ? "size-7" : "size-9", className)}>
  <AssistantLabMark {lab} size={size === "sm" ? "sm" : "md"} />
</span>
