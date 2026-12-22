<!-- A provider's own artwork and details for one title, shared by lookup results and request cards. -->
<script lang="ts">
  import type { AssistantProviderTitle } from "$lib/api/generated/model";
  import { providerArtworkShape, providerTitleFacts } from "$lib/assistant/assistant-providers";
  import AssistantArtwork from "./AssistantArtwork.svelte";

  interface Props {
    title: AssistantProviderTitle;
    /** Opens the title in the library, once it is there. */
    href?: string;
    onnavigate?: () => void;
  }

  let { title, href, onnavigate }: Props = $props();
</script>

<div class="flex min-w-0 items-start gap-3">
  <AssistantArtwork entityId={title.localEntityId} src={title.imageUrl} shape={providerArtworkShape(title)} class="w-16" />
  <div class="min-w-0 flex-1">
    {#if href}
      <a {href} class="line-clamp-2 font-heading text-sm font-semibold text-text-primary hover:underline" onclick={() => onnavigate?.()}>{title.title}</a>
    {:else}
      <p class="line-clamp-2 font-heading text-sm font-semibold text-text-primary">{title.title}</p>
    {/if}
    <p class="mt-0.5 text-mono-sm text-text-muted">{providerTitleFacts(title).join(" · ")}</p>
    {#if title.overview}<p class="mt-1 line-clamp-3 text-sm text-text-secondary">{title.overview}</p>{/if}
  </div>
</div>
