<script lang="ts">
  import type { EntityThumbnailMetaIcon } from "$lib/entities/entity-thumbnail";
  import { thumbnailMetaIcon } from "$lib/entities/entity-kind-icons";

  let { icon, size = 13 }: { icon: EntityThumbnailMetaIcon; size?: number } = $props();

  const MetaIcon = $derived(thumbnailMetaIcon(icon));
</script>

<MetaIcon {size} />
