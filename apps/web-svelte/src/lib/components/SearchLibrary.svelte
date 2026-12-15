<script lang="ts">
  import { resolve } from "$app/paths";
  import { ChevronDown } from "@lucide/svelte";
  import { buttonVariants, cn, DropdownMenu } from "@prismedia/ui-svelte";
  import { useNavCustomization } from "$lib/stores/nav-customization.svelte";
  import { appShellNavIconMap } from "./app-shell-nav-icon-map";

  const nav = useNavCustomization();
</script>

{#if nav.visibleSections.length}
  <nav aria-label="Browse library">
    <h2>Library</h2>
    <div class="groups">
      {#each nav.visibleSections as section (section.id)}
        {@const Icon = appShellNavIconMap[section.items[0].icon]}
        <DropdownMenu.Root>
          <DropdownMenu.Trigger
            class={cn(buttonVariants({ variant: "ghost" }), "browse-trigger")}
            style={`--group-color: ${section.accent}`}
            title={section.label}
          >
            {#if Icon}<Icon class="size-5" aria-hidden="true" />{/if}
            <span class="truncate">{section.label}</span>
            <ChevronDown class="ml-auto size-3.5 text-text-muted" />
          </DropdownMenu.Trigger>
          <DropdownMenu.Content align="start" class="w-56">
            <DropdownMenu.Group>
              {#each section.items as item (item.href)}
                {@const ItemIcon = appShellNavIconMap[item.icon]}
                <DropdownMenu.Item>
                  {#snippet child({ props })}
                    <a {...props} href={resolve(item.href as "/")} class="flex min-h-10 items-center gap-3 px-3">
                      {#if ItemIcon}<ItemIcon class="size-4" />{/if}
                      {item.label}
                    </a>
                  {/snippet}
                </DropdownMenu.Item>
              {/each}
            </DropdownMenu.Group>
          </DropdownMenu.Content>
        </DropdownMenu.Root>
      {/each}
    </div>
  </nav>
{/if}

<style>
  nav { container-type: inline-size; }
  h2 { font: 600 clamp(1.4rem, 2.3cqi, 2rem)/1.2 var(--font-heading); letter-spacing: -.025em; margin-bottom: 1rem; }
  .groups { display: grid; grid-template-columns: repeat(auto-fit,minmax(min(100%,8.4rem),1fr)); gap: .7rem; }
  .groups :global(.browse-trigger) {
    display:flex; min-width:0; justify-content:flex-start; gap:.5rem; font-size:.94rem;
    min-height:3.75rem; background:var(--color-surface-1); padding:0 .65rem;
  }
  .groups :global(.browse-trigger:hover), .groups :global(.browse-trigger[data-state="open"]) { background:var(--color-surface-2); }
  .groups :global(.browse-trigger svg:first-child) { color:color-mix(in srgb, var(--group-color) 82%, white); }
  @container (min-width: 34rem) and (max-width: 63rem) {
    .groups { grid-template-columns:repeat(auto-fit,minmax(max(8.4rem,22%),1fr)); }
  }
  @container (min-width: 34rem) and (max-width: 42rem) {
    .groups { grid-template-columns: repeat(3,minmax(0,1fr)); }
  }
  @container (max-width: 34rem) {
    .groups { grid-template-columns: repeat(2,minmax(0,1fr)); gap:.55rem; }
    .groups :global(.browse-trigger) { min-height:3.35rem; gap:.55rem; padding:0 .75rem; }
  }
</style>
