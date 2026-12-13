<script lang="ts">
  import { PhotoControls } from "$lib/photos/photo-controls.svelte";
  import PhotoBrowser from "./PhotoBrowser.svelte";

  const controls = new PhotoControls();
</script>

<PhotoBrowser {controls} surfaceId="photos" showAnniversaries />
