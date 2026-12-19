<!--
  A compact, expandable record of one step the assistant took, such as a search. State is
  shown by icon and text, not color alone.
-->
<script lang="ts">
  import type { Snippet } from "svelte";
  import { Check, ChevronRight, CircleAlert, LoaderCircle } from "@lucide/svelte";
  import { cn } from "../../lib/utils";
  import * as Collapsible from "../ui/collapsible";

  interface Props {
    label: string;
    status: "running" | "done" | "error";
    detail?: string;
    children?: Snippet;
    class?: string;
  }

  let { label, status, detail, children, class: className }: Props = $props();
  let open = $state(false);
</script>

<Collapsible.Root bind:open class={cn("text-mono-sm", className)}>
  <Collapsible.Trigger
    class="group flex w-full min-w-0 items-center gap-2 rounded-xs py-1 text-left text-text-muted transition-colors duration-fast hover:text-text-primary focus-visible:outline-none focus-visible:shadow-focus-accent disabled:cursor-default"
    disabled={!children}
  >
    {#if status === "running"}
      <LoaderCircle class="size-3.5 shrink-0 animate-spin motion-reduce:animate-none" aria-hidden="true" />
      <span class="sr-only">Running:</span>
    {:else if status === "error"}
      <CircleAlert class="size-3.5 shrink-0 text-error-text" aria-hidden="true" />
      <span class="sr-only">Failed:</span>
    {:else}
      <Check class="size-3.5 shrink-0" aria-hidden="true" />
      <span class="sr-only">Done:</span>
    {/if}
    <span class="min-w-0 truncate">{label}</span>
    {#if detail}<span class="shrink-0 text-text-disabled">{detail}</span>{/if}
    {#if children}
      <ChevronRight class="ml-auto size-3.5 shrink-0 transition-transform duration-fast group-data-[state=open]:rotate-90" aria-hidden="true" />
    {/if}
  </Collapsible.Trigger>
  {#if children}
    <Collapsible.Content class="pt-1 pl-5.5">
      {@render children()}
    </Collapsible.Content>
  {/if}
</Collapsible.Root>
