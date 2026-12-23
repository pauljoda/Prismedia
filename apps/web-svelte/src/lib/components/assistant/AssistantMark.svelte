<script lang="ts">
  import LogoMark from "$lib/components/LogoMark.svelte";

  /** The assistant's identity: the mark, restacking its papers while a reply is worked on. Decorative. */
  interface Props {
    /** Size in pixels. */
    size?: number;
    working?: boolean;
    class?: string;
  }

  let { size = 20, working = false, class: className }: Props = $props();
</script>

<LogoMark {size} alt="" stacking={working} class={className} />
