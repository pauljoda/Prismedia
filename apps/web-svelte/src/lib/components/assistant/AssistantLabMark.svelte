<!--
  A small tile naming the lab that made a model: its initials on a flat spectrum hue chosen from
  the lab's name, so each lab keeps the same colour everywhere.
-->
<script lang="ts">
  import { cn } from "@prismedia/ui-svelte";
  import type { ModelLab } from "$lib/components/settings/assistant/assistant-models";

  interface Props {
    lab: ModelLab;
    size?: "sm" | "md";
    class?: string;
  }

  let { lab, size = "md", class: className }: Props = $props();

  const HUES = ["red", "orange", "yellow", "green", "cyan", "blue", "violet", "magenta"];

  const hue = $derived.by(() => {
    let hash = 0;
    for (const char of lab.key) hash = (hash * 31 + char.charCodeAt(0)) >>> 0;
    return `var(--color-material-spectrum-${HUES[hash % HUES.length]})`;
  });
</script>

<span aria-hidden="true" style:--lab-hue={hue}
  class={cn("grid shrink-0 place-items-center rounded-xs border font-mono leading-none font-semibold tracking-tight",
    "border-[color-mix(in_srgb,var(--lab-hue)_55%,transparent)] bg-[color-mix(in_srgb,var(--lab-hue)_16%,var(--color-surface-2))] text-[color-mix(in_srgb,var(--lab-hue)_70%,white)]",
    size === "sm" ? "size-4 text-[0.55rem]" : "size-6 text-[0.65rem]", className)}>
  {lab.monogram}
</span>
