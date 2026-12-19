<!--
  The assistant's identity: the colored prism. While a reply is being worked on, dispersed light
  turns behind it. Decorative; the surrounding text names the assistant.
-->
<script lang="ts">
  import { cn } from "@prismedia/ui-svelte";

  interface Props {
    /** Size in pixels. */
    size?: number;
    working?: boolean;
    class?: string;
  }

  let { size = 20, working = false, class: className }: Props = $props();
</script>

<span class={cn("assistant-mark", className)} style:width={`${size}px`} style:height={`${size}px`} data-working={working || undefined} aria-hidden="true">
  <img src="/brand/prismedia-prism-color.png" alt="" draggable="false" />
</span>
