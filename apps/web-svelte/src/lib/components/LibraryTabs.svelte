<script lang="ts">
  import { useNavCustomization } from "$lib/stores/nav-customization.svelte";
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
  <nav aria-label={section.label} class="scrollbar-hidden">
    {#each tabs as item (item.href)}
      <a href={item.href} aria-current={item.href === path ? "page" : undefined}
        use:reveal={item.href === path}>{item.label}</a>
    {/each}
  </nav>
{:else}
  <span class="truncate text-text-secondary">{fallback}</span>
{/if}

<style>
  nav { display: flex; min-width: 0; overflow-x: auto; gap: clamp(.9rem, 2vw, 1.8rem); }
  a {
    display: flex;
    align-items: center;
    position: relative;
    flex: none;
    height: var(--prismedia-canvas-header-height);
    white-space: nowrap;
    color: var(--color-text-muted);
    font: 500 .95rem var(--font-heading);
  }
  @media (max-width: 640px) {
    nav { gap: .75rem; }
    a { font-size: .875rem; }
  }
  @media (max-width: 360px) {
    nav { gap: .5rem; }
    a { font-size: .8rem; }
  }
  a:hover, a[aria-current] { color: var(--color-text-primary); }
  a:focus-visible { outline-offset: -3px; }
  a[aria-current]::after {
    content: "";
    position: absolute;
    bottom: 0;
    inset-inline: 0;
    height: 3px;
    background: var(--library-accent);
  }
</style>
