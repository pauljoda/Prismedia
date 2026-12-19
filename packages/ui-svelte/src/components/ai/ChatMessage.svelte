<!--
  One turn of a conversation. Prompts sit on a raised surface at the end of the line; replies
  run full width on the canvas so evidence and cards have room.
-->
<script lang="ts">
  import type { Snippet } from "svelte";
  import { cn } from "../../lib/utils";

  interface Props {
    from: "user" | "assistant";
    class?: string;
    children: Snippet;
  }

  let { from, class: className, children }: Props = $props();
</script>

<article
  class={cn(
    "flex min-w-0 flex-col gap-3",
    from === "user" && "ml-10 self-end rounded-md bg-surface-3 px-3.5 py-2.5 text-text-primary",
    from === "assistant" && "w-full text-text-secondary",
    className,
  )}
  aria-label={from === "user" ? "You" : "Assistant"}
>
  {@render children()}
</article>
