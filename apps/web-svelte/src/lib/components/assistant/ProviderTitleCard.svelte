<!--
  A title a metadata provider lists, cited by a reply. It links to the library when the title is
  there, and otherwise to the request page with that exact record selected.
-->
<script lang="ts">
  import { Download } from "@lucide/svelte";
  import { buttonVariants, cn } from "@prismedia/ui-svelte";
  import type { AssistantProviderTitle } from "$lib/api/generated/model";
  import { getGetPluginIconUrl } from "$lib/api/generated/prismedia";
  import { requestReviewHref } from "$lib/assistant/assistant-providers";
  import PluginIcon from "$lib/components/plugins/PluginIcon.svelte";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import { entityKindForRequest } from "$lib/requests/request-helpers";
  import { useSession } from "$lib/stores/session.svelte";
  import AssistantProviderSummary from "./AssistantProviderSummary.svelte";

  interface Props {
    title: AssistantProviderTitle;
    /** Called after navigation starts, so a full-screen chat can step aside. */
    onnavigate?: () => void;
  }

  let { title, onnavigate }: Props = $props();

  const session = useSession();
  const libraryHref = $derived(title.localEntityId ? resolveEntityHref(entityKindForRequest(title.request.kind), title.localEntityId) : undefined);
  const standing = $derived(title.owned ? "In your library" : title.localEntityId ? "Tracked in your library" : "Not in your library");
</script>

<article class="rounded-md border border-border-subtle bg-surface-1 p-3" aria-label={`${title.providerName}: ${title.title}`}>
  <AssistantProviderSummary {title} href={libraryHref} {onnavigate} />
  <div class="mt-2.5 flex flex-wrap items-center gap-2">
    <PluginIcon name={title.providerName} iconUrl={getGetPluginIconUrl(title.request.pluginId)} class="size-6" />
    <span class="text-mono-sm text-text-muted">{title.providerName} · {standing}</span>
    {#if session.canRequestContent && !title.owned}
      <a href={requestReviewHref(title.request)} class={cn(buttonVariants({ size: "sm", variant: "secondary" }), "ml-auto")} onclick={() => onnavigate?.()}>
        <Download class="size-3.5" aria-hidden="true" />Review request
      </a>
    {/if}
  </div>
</article>
