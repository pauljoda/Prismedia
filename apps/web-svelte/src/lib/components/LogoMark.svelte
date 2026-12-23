<script lang="ts">
  import { PrismMark } from "./prism-mark";

  interface Props {
    class?: string;
    size?: number;
    /** Name read aloud; empty when the words beside the mark already say it. */
    alt?: string;
    /** Deals the sheets onto the stack over and over while something loads. */
    stacking?: boolean;
    /** Warm papers only: the shell's sign that restricted media is showing. */
    warm?: boolean;
  }

  let { class: className, size = 28, alt = "Prismedia", stacking = false, warm = false }: Props = $props();
  const id = $props.id();
  const sheets = $derived(PrismMark.at(size).sheets(warm));
</script>

<svg
  class={className}
  width={size}
  height={size}
  viewBox={PrismMark.viewBox}
  role={alt ? "img" : undefined}
  aria-label={alt || undefined}
  aria-hidden={alt ? undefined : "true"}
  focusable="false"
>
  <defs>
    <clipPath id="{id}-outline"><path d={PrismMark.outline} /></clipPath>
    <filter id="{id}-shadow" x="-25%" y="-25%" width="160%" height="160%">
      <feDropShadow dx="0.6" dy="1.7" stdDeviation="1.6" flood-color="#000" flood-opacity="0.44" />
    </filter>
  </defs>
  {#each sheets as sheet, index (index)}
    <g class="prism-sheet" data-stacking={stacking || undefined} style:--sheet={index}>
      <g clip-path={index ? `url(#${id}-outline)` : undefined}>
        <path d={sheet.path} fill={sheet.color} filter="url(#{id}-shadow)" />
      </g>
    </g>
  {/each}
</svg>

<style>
  svg {
    display: block;
    flex: none;
    overflow: visible;
  }

  .prism-sheet {
    transform-box: view-box;
    transform-origin: 0% 100%;
  }
</style>
