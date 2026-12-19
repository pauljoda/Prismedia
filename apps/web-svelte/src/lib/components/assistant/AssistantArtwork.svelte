<!--
  Artwork for an Entity a reply mentions, resolved through the session's batched cache. A frame
  the evidence already carries wins over the Entity's cover. Decorative: the card beside it
  names the title.
-->
<script lang="ts">
  import { cn } from "@prismedia/ui-svelte";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";

  interface Props {
    entityId: string | null | undefined;
    /** A frame or image that already belongs to the evidence. */
    src?: string | null;
    shape?: "video" | "poster" | "square";
    class?: string;
  }

  let { entityId, src = null, shape = "video", class: className }: Props = $props();

  const assistant = useAssistantSession();
  const thumbnail = $derived(src ? null : assistant.artwork.get(entityId));
  const url = $derived(src ?? thumbnail?.coverThumbUrl ?? thumbnail?.coverUrl ?? null);
  let failed = $state(false);
</script>

<span
  class={cn(
    "assistant-artwork relative block shrink-0 overflow-hidden rounded-sm bg-surface-3",
    shape === "video" && "aspect-video",
    shape === "poster" && "aspect-[2/3]",
    shape === "square" && "aspect-square",
    className,
  )}
  data-loading={thumbnail === undefined && !src ? "" : undefined}
  aria-hidden="true"
>
  {#if url && !failed}
    <img src={url} alt="" loading="lazy" decoding="async" class="absolute inset-0 size-full object-cover" onerror={() => (failed = true)} />
  {/if}
</span>
