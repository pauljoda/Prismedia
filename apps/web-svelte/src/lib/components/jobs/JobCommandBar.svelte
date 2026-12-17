<script lang="ts">
  import { ChevronDown, Loader2, Plus } from "@lucide/svelte";
  import { DropdownMenu, buttonVariants } from "@prismedia/ui-svelte";
  import { RUN_CATALOG } from "$lib/jobs/run-catalog";

  let { onRun, pendingType }: {
    onRun: (jobType: string) => void;
    pendingType: string | null;
  } = $props();
</script>

<DropdownMenu.Root>
  <DropdownMenu.Trigger class={buttonVariants({ variant: "primary", size: "sm" })} disabled={pendingType !== null}>
    {#if pendingType}<Loader2 class="animate-spin motion-reduce:animate-none" />{:else}<Plus />{/if}
    Run job <ChevronDown />
  </DropdownMenu.Trigger>
  <DropdownMenu.Content align="end" class="w-[min(90vw,20rem)]">
    {#each RUN_CATALOG as group, index (group.id)}
      {#if index}<DropdownMenu.Separator />{/if}
      <DropdownMenu.Group>
        <DropdownMenu.Label>{group.title}</DropdownMenu.Label>
        {#each group.entries as entry (entry.jobType)}
          {@const Icon = entry.icon}
          <DropdownMenu.Item onSelect={() => onRun(entry.jobType)} title={entry.description}>
            <Icon />{entry.label}
          </DropdownMenu.Item>
        {/each}
      </DropdownMenu.Group>
    {/each}
  </DropdownMenu.Content>
</DropdownMenu.Root>
