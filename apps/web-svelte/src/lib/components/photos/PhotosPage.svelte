<script lang="ts">
  import { page } from "$app/state";
  import { X } from "@lucide/svelte";
  import { buttonVariants } from "@prismedia/ui-svelte";
  import { PhotoControls } from "$lib/photos/photo-controls.svelte";
  import { formatDays, scopeFrom } from "$lib/photos/photo-places";
  import PhotoBrowser from "./PhotoBrowser.svelte";

  const controls = new PhotoControls();

  /** A place or trip the map led here for. */
  const scope = $derived(scopeFrom(new URLSearchParams(page.url.search)));
  const label = $derived(scope && [scope.name, scope.days && formatDays(scope.days)].filter(Boolean).join(" · "));
</script>

<PhotoBrowser
  {controls}
  lead={scope ? chosen : undefined}
  scope={scope?.filters}
  showAnniversaries={!scope}
  startSelected={scope?.selected}
  surfaceId="photos"
/>

{#snippet chosen()}
  <div>
    <a href="/photos" class={buttonVariants({ variant: "secondary", size: "sm" })} aria-label={`Remove ${label || "place"}`}>
      {label || "Place"}<X class="size-3.5" />
    </a>
  </div>
{/snippet}
