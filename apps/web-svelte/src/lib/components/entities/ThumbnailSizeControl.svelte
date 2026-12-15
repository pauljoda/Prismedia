<script lang="ts">
  import { Grid2x2, Grid3x3, Scaling } from "@lucide/svelte";
  import { buttonVariants, Popover, Slider } from "@prismedia/ui-svelte";

  /** Sets how densely thumbnails are packed. A slider where there is room, behind a button on phones. */
  interface Props {
    /** Names the slider for assistive technology. */
    label: string;
    max: number;
    min: number;
    onChange: (value: number) => void;
    /** Higher values show more, smaller thumbnails. */
    value: number;
  }

  let { label, max, min, onChange, value }: Props = $props();
</script>

<div class="thumb-size-inline" title="Drag to change thumbnail size">
  <Grid2x2 class="size-3 shrink-0 text-text-disabled" aria-hidden="true" />
  <Slider type="single" {min} {max} step={1}
    bind:value={() => value, onChange} thumbLabel={label} class="min-h-0 w-20" />
  <Grid3x3 class="size-3.5 shrink-0 text-text-disabled" aria-hidden="true" />
</div>

<div class="thumb-size-compact">
  <Popover.Root>
    <Popover.Trigger class={buttonVariants({ variant: "ghost", size: "icon-sm" })} title="Thumbnail size" aria-label="Thumbnail size">
      <Scaling class="size-4" />
    </Popover.Trigger>
    <Popover.Content align="end" aria-label="Thumbnail size" class="w-52 flex-row items-center gap-3 px-3 py-2">
      <Grid2x2 class="size-3.5 shrink-0 text-text-disabled" aria-hidden="true" />
      <Slider type="single" {min} {max} step={1}
        bind:value={() => value, onChange} thumbLabel={label} />
      <Grid3x3 class="size-4 shrink-0 text-text-disabled" aria-hidden="true" />
    </Popover.Content>
  </Popover.Root>
</div>

<style>
  .thumb-size-inline {
    display: none;
    align-items: center;
    gap: 0.45rem;
    padding: 0 0.55rem;
    height: 2rem;
  }

  .thumb-size-compact {
    display: inline-flex;
  }

  @media (min-width: 520px) {
    .thumb-size-inline {
      display: inline-flex;
    }
    .thumb-size-compact {
      display: none;
    }
  }
  @container grid-tools (max-width: 74rem) {
    .thumb-size-inline { display: none; }
    .thumb-size-compact { display: inline-flex; }
  }
</style>
