<script lang="ts">
  import { page } from "$app/state";
  import PhotoAlbumPage from "$lib/components/photos/PhotoAlbumPage.svelte";
</script>

{#key page.params.id}
  <PhotoAlbumPage id={page.params.id ?? ""} />
{/key}
