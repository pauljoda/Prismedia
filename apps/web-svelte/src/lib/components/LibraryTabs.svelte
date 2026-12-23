<script lang="ts">
  import { useNavCustomization } from "$lib/stores/nav-customization.svelte";
  import { SelectionGlide } from "@prismedia/ui-svelte";
  import { isLibraryPath } from "$lib/nav/library-landing";

  let { path, fallback }: { path: string; fallback: string } = $props();
  const nav = useNavCustomization();
  const section = $derived(nav.sectionFor(path));
  const tabs = $derived(section?.items.filter(item => isLibraryPath(item.href)) ?? []);

  function reveal(node: HTMLAnchorElement, current: boolean) {
    const show = (active: boolean) => {
      if (active) node.scrollIntoView?.({ block: "nearest", inline: "nearest" });
    };
    show(current);
    return { update: show };
  }
</script>

{#if section && tabs.length > 1}
  <nav aria-label={section.label} class="scrollbar-hidden" {@attach SelectionGlide.attach}>
    {#each tabs as item (item.href)}
      <a href={item.href} class="glide-item" aria-current={item.href === path ? "page" : undefined}
        use:reveal={item.href === path}>{item.label}</a>
    {/each}
  </nav>
{:else}
  <span class="truncate text-text-secondary">{fallback}</span>
{/if}

<style>
  nav { display: flex; min-width: 0; margin-inline-start: -0.75rem; padding-block: 0.25rem; overflow-x: auto; }
  a {
    --glide-sheet: rgb(0 0 0 / 0.26);
    display: flex;
    align-items: center;
    flex: none;
    height: 2.25rem;
    padding-inline: 0.75rem;
    border-radius: var(--radius-md);
    white-space: nowrap;
    color: var(--color-text-secondary);
    font-weight: 600;
    transition: color var(--duration-fast) var(--ease-default);
  }
  a:hover, a[aria-current] { color: var(--color-text-primary); }
  a:focus-visible { outline-offset: -3px; }
  @media (max-width: 640px) {
    a { padding-inline: 0.6rem; font-size: var(--text-control); }
  }
</style>
