<script lang="ts">
  import type { Component } from "svelte";
  import { SearchInput } from "@prismedia/ui-svelte";
  import ManagePageHeader from "$lib/components/manage/ManagePageHeader.svelte";

  interface Props {
    title: string;
    icon: Component;
    searchLabel?: string;
    query?: string;
    loading?: boolean;
  }

  let { title, icon, searchLabel, query = $bindable(""), loading = false }: Props = $props();
</script>

<ManagePageHeader {title} {icon} class="settings-header">
  {#snippet actions()}
    {#if searchLabel}
      <SearchInput ariaLabel={searchLabel} placeholder={searchLabel} bind:value={query} {loading} />
    {/if}
  {/snippet}
</ManagePageHeader>

<style>
  :global(.settings-header > div:first-child > div:last-child) {
    flex: 1 1 17rem;
    max-width: 28rem;
    min-width: 0;
  }

  :global(.settings-header > div:first-child > div:last-child:empty) {
    display: none;
  }
</style>
