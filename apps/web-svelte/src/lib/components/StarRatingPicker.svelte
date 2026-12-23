<script lang="ts">
  import { Star } from "@lucide/svelte";
  import { ToggleButton, cn } from "@prismedia/ui-svelte";

  interface Props {
    value: number | null;
    max?: number;
    disabled?: boolean;
    compactLabels?: boolean;
    /** Compact rows opt into the smaller shared control size. */
    size?: "sm" | "default" | "detail-icon";
    onChange?: (value: number | null) => void;
    readOnly?: boolean;
    ariaLabelPrefix?: string;
  }

  let {
    value,
    max = 5,
    disabled = false,
    compactLabels = false,
    size = "default",
    onChange,
    readOnly = false,
    ariaLabelPrefix = "Set",
  }: Props = $props();

  const stars = $derived(value ? Math.max(0, Math.min(max, Math.round(value))) : 0);
  let hovered = $state(0);
</script>

{#if readOnly}
  <div class="flex items-center gap-0.5">
    {#each Array.from({ length: max }) as _, i (i)}
      <Star
        class={cn(
          "size-icon",
          i < stars ? "fill-current text-[var(--entity-accent)]" : "text-text-disabled",
        )}
      />
    {/each}
  </div>
{:else}
  <!-- svelte-ignore a11y_no_static_element_interactions -->
  <div class={cn("flex items-center", size !== "sm" && "-ml-[7px] pointer-coarse:-ml-[9px]")} onmouseleave={() => (hovered = 0)}>
    {#each Array.from({ length: max }) as _, i (i)}
      {@const starIdx = i + 1}
      {@const active = hovered > 0 ? starIdx <= hovered : starIdx <= stars}
      <ToggleButton variant="default" {size} class={cn(size === "detail-icon" ? null : size === "sm" ? "size-control-sm" : "size-control", "w-8 min-w-0 p-0 shadow-none pointer-coarse:w-9 data-[state=on]:bg-transparent data-[state=on]:bg-none data-[state=on]:shadow-none")} {disabled}
        onmouseenter={() => (hovered = starIdx)}
        bind:pressed={() => starIdx <= stars, () => {
          const newVal = starIdx === stars ? null : starIdx;
          onChange?.(newVal);
        }}
        aria-label={compactLabels ? `${ariaLabelPrefix} ${starIdx}` : `${ariaLabelPrefix} ${starIdx} star rating`}
      >
        <Star
          class={cn(
            size === "detail-icon" ? "size-detail-icon" : "size-icon", "transition-[color,scale] duration-fast",
            active && hovered > 0 && "scale-110",
            active ? "fill-current text-[var(--entity-accent)]" : "text-muted-foreground",
          )}
        />
      </ToggleButton>
    {/each}
  </div>
{/if}
