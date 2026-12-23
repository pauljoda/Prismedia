<script lang="ts">
  import type { Component, Snippet } from "svelte";
  import { Empty } from "@prismedia/ui-svelte";
  import PrismediaLoadingMark from "./PrismediaLoadingMark.svelte";

  interface Props {
    /** Contextual icon (lucide component) shown centered in the badge. */
    icon: Component;
    title: string;
    description?: string;
    /** Shows the loading mark in place of the icon. */
    busy?: boolean;
    /** Optional action row rendered beneath the explanatory copy. */
    children?: Snippet;
  }

  let { icon, title, description, busy = false, children }: Props = $props();
  const Icon = $derived(icon);
</script>

<Empty.Root
  class={["min-h-36 p-6", busy && "late-placeholder"]}
  role={busy ? undefined : "status"}
  aria-busy={busy || undefined}
>
  <Empty.Header>
    {#if busy}
      <PrismediaLoadingMark label={title} compact />
    {:else}
      <Empty.Media variant="icon">
        <Icon aria-hidden="true" />
      </Empty.Media>
    {/if}
    <Empty.Title class="text-base font-semibold">{title}</Empty.Title>
    {#if description}
      <Empty.Description>{description}</Empty.Description>
    {/if}
  </Empty.Header>
  {#if children}
    <Empty.Content>{@render children()}</Empty.Content>
  {/if}
</Empty.Root>
