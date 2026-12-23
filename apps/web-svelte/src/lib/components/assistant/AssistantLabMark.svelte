<script lang="ts">
  import { cn, Paper } from "@prismedia/ui-svelte";
  import type { ModelLab } from "$lib/components/settings/assistant/assistant-models";

  interface Props {
    lab: ModelLab;
    size?: "sm" | "md";
    class?: string;
  }

  let { lab, size = "md", class: className }: Props = $props();

  // Local Lobe Icons (MIT). Never request icons from a third party while browsing private models.
  const icons = new Map(Object.entries({
    openai: "openai", openrouter: "openrouter", anthropic: "claude-color", google: "gemini-color", "x-ai": "grok", xai: "grok",
    deepseek: "deepseek-color", qwen: "qwen-color", mistralai: "mistral-color", "meta-llama": "meta-color",
  }));
  const icon = $derived(icons.get(lab.key));

  const hue = $derived.by(() => {
    let hash = 0;
    for (const char of lab.key) hash = (hash * 31 + char.charCodeAt(0)) >>> 0;
    return Paper.all[hash % Paper.all.length].bright;
  });
</script>

{#if icon}
  <img alt="" src={`/icons/model-labs/${icon}.svg`} class={cn("shrink-0", size === "sm" ? "size-4" : "size-5",
    !icon.endsWith("-color") && "invert", className)} />
{:else}
  <span aria-hidden="true" style:--lab-hue={hue}
    class={cn("grid shrink-0 place-items-center rounded-xs border tabular-nums leading-none font-semibold tracking-tight",
      "border-[color-mix(in_srgb,var(--lab-hue)_55%,transparent)] bg-[color-mix(in_srgb,var(--lab-hue)_16%,var(--color-surface-2))] text-[color-mix(in_srgb,var(--lab-hue)_70%,white)]",
      size === "sm" ? "size-4 text-caption" : "size-6 text-caption", className)}>
    {lab.monogram}
  </span>
{/if}
