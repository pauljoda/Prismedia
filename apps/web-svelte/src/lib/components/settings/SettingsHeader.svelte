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

<ManagePageHeader {title} {icon}>
  {#snippet actions()}
    {#if searchLabel}
      <SearchInput ariaLabel={searchLabel} placeholder={searchLabel} bind:value={query} {loading} />
    {/if}
  {/snippet}
</ManagePageHeader>
