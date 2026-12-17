<script lang="ts">
  import { Button, Slider } from "@prismedia/ui-svelte";
  import { Sun, Blend, Undo2 } from "@lucide/svelte";
  import type { VisualFilterAdjustments } from "$lib/entities/visual-filters";

  let {
    values = $bindable(), disabled = false,
  }: {
    values: VisualFilterAdjustments;
    disabled?: boolean;
  } = $props();

  const groups = [
    { title: "Light", icon: Sun, channels: [
      { key: "shadows", label: "Shadows" },
      { key: "brightness", label: "Brightness" },
      { key: "contrast", label: "Contrast" },
    ] },
    { title: "Color", icon: Blend, channels: [
      { key: "saturation", label: "Saturation" },
      { key: "warmth", label: "Warmth" },
      { key: "hue", label: "Hue" },
    ] },
  ] as const;

  function adjust(key: keyof VisualFilterAdjustments, value: number) {
    values = { ...values, [key]: value };
  }
</script>

{#each groups as group (group.title)}
  <fieldset class="channels min-w-0" {disabled}>
    <legend class="flex items-center gap-2 font-heading font-semibold text-sm">
      <group.icon class="size-4 text-text-secondary" /> {group.title}
    </legend>
    {#each group.channels as { key, label } (key)}
      {@const limit = key === "hue" ? 180 : 100}
      {@const value = values[key]}
      <div data-channel={key} class="channel">
        <div class="flex justify-between items-center text-sm">
          <span class="text-text-secondary">{label}</span>
          <Button variant="ghost" size="sm" class="reset h-8 gap-2 px-1 font-mono text-xs tabular-nums disabled:opacity-60"
            disabled={disabled || !value} title={"Reset " + label.toLowerCase()} aria-label={"Reset " + label.toLowerCase()}
            onclick={() => adjust(key, 0)}>
            {#if value}<Undo2 class="size-3 text-text-secondary" />{/if}
            <span>{value > 0 ? "+" : ""}{value}{key === "hue" ? "°" : ""}</span>
          </Button>
        </div>
        <Slider type="single" min={-limit} max={limit} step={1} {disabled}
          thumbLabel={label} value={value} class="min-h-9"
          onValueChange={next => adjust(key, next)} />
      </div>
    {/each}
  </fieldset>
{/each}

<style>
  .channels { margin-block: 1rem; }
  .channels legend { margin-bottom: .5rem; }
  .channels + .channels { margin-top: 1.25rem; }
  .channel { padding-inline: .375rem; }
  .channel :global(.reset) { margin-right: -.5rem; }
  /* These are functional colour scales. The surrounding chrome stays neutral. */
  [data-channel="shadows"] { --ramp: #111215, #505157 38%, #c9cacf; }
  [data-channel="brightness"] { --ramp: #24252a, #909196, white; }
  [data-channel="contrast"] { --ramp: #88898d, #46474b 45%, #f1f1f3; }
  [data-channel="saturation"] { --ramp: #88898d, #bd8992, #ff3359; }
  [data-channel="warmth"] { --ramp: #6098ff, #dadadd, #ffb044; }
  [data-channel="hue"] { --ramp: #5ed9dc, #658df9, #cc6dec, #f96b66, #f5cb56, #88da6d, #5ed9dc; }
  .channel :global([data-slot="slider-track"]) {
    background: linear-gradient(90deg, var(--ramp));
    height: .4375rem;
    border-radius: var(--radius-xs);
    box-shadow: inset 0 0 0 1px rgb(255 255 255 / .12);
  }
  .channel :global([data-slot="slider-range"]) { background: transparent; }
  .channel :global([data-slot="slider"])::before {
    content: ""; position: absolute; left: 50%; width: 1px; height: 1rem;
    background: var(--color-text-secondary); pointer-events: none;
  }
  .channel :global([data-slot="slider-thumb"]) {
    width: 1rem; height: 1rem; border-radius: 50%;
    background: transparent; border: 3px solid white;
    box-shadow: 0 0 0 1px rgb(0 0 0 / .5), 0 1px 4px black, inset 0 0 0 1px rgb(0 0 0 / .35);
  }
  .channel :global([data-slot="slider-thumb"]:focus-visible) { outline: 2px solid white; outline-offset: 3px; }
  @media (pointer: coarse) {
    .channel :global([data-slot="slider"]) { min-height: 2.75rem; }
    .channel :global([data-slot="slider-thumb"]) { width: 1.25rem; height: 1.25rem; }
  }
</style>
