<script lang="ts">
  import { CircleAlert, FileQuestion } from "@lucide/svelte";
  import { buttonVariants } from "@prismedia/ui-svelte";
  import { page } from "$app/state";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";

  const missing = $derived(page.status === 404);
</script>

<svelte:head><title>{missing ? "Page not found" : "Something went wrong"} · Prismedia</title></svelte:head>

<StatePlaceholder icon={missing ? FileQuestion : CircleAlert} title={missing ? "Page not found" : "Something went wrong"}>
  <a href="/" class={buttonVariants({ variant: "secondary", size: "sm" })}>Home</a>
</StatePlaceholder>
