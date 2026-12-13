<script lang="ts">
  import { goto } from "$app/navigation";
  import { resolve } from "$app/paths";
  import { page } from "$app/state";
  import EntityDetailPageState from "$lib/components/entities/EntityDetailPageState.svelte";
  import { useEntityDetailPage } from "$lib/components/entities/entity-detail-page-controller.svelte";
  import { fetchEntity, type EntityCardFull } from "$lib/api/entities";
  import { getCollectionConfigurationCapability } from "$lib/api/capabilities";
  import CollectionEditor from "./CollectionEditor.svelte";

  /** Loads the collection in the address for editing. Viewers who may not edit it are sent back to it. */
  interface Props {
    /** Edits the collection as a photo album. */
    album?: boolean;
  }

  let { album = false }: Props = $props();

  const detail = useEntityDetailPage<EntityCardFull>({
    loadKey: () => page.params.id ?? "",
    reloadOnNsfwChange: false,
    load: async ({ signal }) => {
      const id = page.params.id ?? "";
      const loaded = await fetchEntity(id, { signal });
      if (!getCollectionConfigurationCapability(loaded.capabilities)?.canEdit) {
        await goto(resolve(`${album ? "/photos/albums" : "/collections"}/${id}` as "/"), { replaceState: true });
        signal.throwIfAborted();
      }
      return loaded;
    },
  });

  const collection = $derived(detail.entity);
</script>

<EntityDetailPageState
  loadState={detail.loadState}
  errorMessage={detail.errorMessage}
  fallbackError="Failed to load collection."
  onRetry={detail.retry}
  showHero={false}
>
  {#if collection}
    <CollectionEditor {album} {collection} />
  {/if}
</EntityDetailPageState>
