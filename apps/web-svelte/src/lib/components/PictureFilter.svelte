<script lang="ts">
  import type { VisualFilterAdjustments } from "$lib/entities/visual-filters";

  /** Bind the generated CSS filter to the picture only, never the containing viewer. */
  let {
    settings, filter = $bindable(""),
  }: {
    settings: VisualFilterAdjustments | null;
    filter?: string;
  } = $props();

  const id = $props.id();
  const exponent = $derived(2 ** (-(settings?.shadows ?? 0) / 100));
  const warmth = $derived((settings?.warmth ?? 0) / 500);

  // Keep ordinary adjustments on the browser's native filter path. Only a
  // nonlinear shadow curve or independent RGB gains need an SVG lookup.
  $effect(() => {
    const parts: string[] = [];
    if (settings?.shadows) parts.push(`url(#${id}-shadows)`);
    if (settings?.brightness) parts.push(`brightness(${100 + settings.brightness}%)`);
    if (settings?.contrast) parts.push(`contrast(${100 + settings.contrast}%)`);
    if (settings?.saturation) parts.push(`saturate(${100 + settings.saturation}%)`);
    if (settings?.warmth) parts.push(`url(#${id}-warmth)`);
    if (settings?.hue) parts.push(`hue-rotate(${settings.hue}deg)`);
    filter = parts.join(" ");
  });
</script>

{#if settings?.shadows || settings?.warmth}
  <svg aria-hidden="true" width="0" height="0" class="pointer-events-none absolute">
    <defs>
      {#if settings.shadows}
        <filter id="{id}-shadows" color-interpolation-filters="sRGB" x="0" y="0" width="100%" height="100%">
          <feComponentTransfer>
            <feFuncR type="gamma" {exponent} />
            <feFuncG type="gamma" {exponent} />
            <feFuncB type="gamma" {exponent} />
          </feComponentTransfer>
        </filter>
      {/if}
      {#if settings.warmth}
        <filter id="{id}-warmth" color-interpolation-filters="sRGB" x="0" y="0" width="100%" height="100%">
          <feComponentTransfer>
            <feFuncR type="linear" slope={1 + warmth} />
            <feFuncB type="linear" slope={1 - warmth} />
          </feComponentTransfer>
        </filter>
      {/if}
    </defs>
  </svg>
{/if}
