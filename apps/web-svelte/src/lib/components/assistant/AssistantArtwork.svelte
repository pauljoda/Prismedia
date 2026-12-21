<!--
  Artwork for an Entity a reply mentions, resolved through the session's batched cache. A frame
  the evidence already carries wins over the Entity's cover. Decorative: the card beside it
  names the title.
-->
<script lang="ts">
  import { THUMBNAIL_HOVER_KIND } from "$lib/api/generated/codes";
  import { loadTrickplayFrames, type TrickplayFrame, cn } from "@prismedia/ui-svelte";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";

  interface Props {
    entityId: string | null | undefined;
    /** A frame or image that already belongs to the evidence. */
    src?: string | null;
    seconds?: number | string | null;
    shape?: "video" | "poster" | "square";
    class?: string;
  }

  let { entityId, src = null, seconds = null, shape = "video", class: className }: Props = $props();

  const assistant = useAssistantSession();
  const thumbnail = $derived(src ? null : assistant.artwork.get(entityId));
  const url = $derived(src ?? thumbnail?.coverThumbUrl ?? thumbnail?.coverUrl ?? null);
  let failed = $state(false);
  let preview = $state.raw<TrickplayFrame | null>(null);

  // Only use an existing, local preview whose interval actually contains the cited moment.
  $effect(() => {
    failed = false;
    preview = null;
    const at = seconds === null ? null : Number(seconds);
    if (at === null || !Number.isFinite(at) || at < 0 || thumbnail?.hoverKind !== THUMBNAIL_HOVER_KIND.sprite || !thumbnail.hoverUrl) return;
    const map = new URL(thumbnail.hoverUrl, location.href);
    if (map.origin !== location.origin) return;
    let current = true;
    void loadTrickplayFrames(map.href).then(frames => {
      const frame = frames.find(item => item.start <= at && item.end > at);
      if (current && frame && frame.width > 0 && frame.height > 0 && new URL(frame.url, location.href).origin === location.origin)
        preview = frame;
    }).catch(() => { /* The cover remains available when a preview is missing. */ });
    return () => { current = false; };
  });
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
  {#if preview}
    <svg viewBox={`${preview.x} ${preview.y} ${preview.width} ${preview.height}`} preserveAspectRatio="xMidYMid meet"
      class="absolute inset-0 size-full overflow-hidden" aria-hidden="true">
      <image href={preview.url} onerror={() => preview = null} />
    </svg>
  {:else if url && !failed}
    <img src={url} alt="" loading="lazy" decoding="async" class="absolute inset-0 size-full object-cover" onerror={() => (failed = true)} />
  {/if}
</span>
