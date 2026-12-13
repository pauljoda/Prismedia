<script lang="ts">
  import { page } from "$app/state";
  import { Camera } from "@lucide/svelte";
  import PageHeader from "$lib/components/PageHeader.svelte";

  const VIEWS = [
    { href: "/photos", label: "Timeline" },
    { href: "/photos/tags", label: "Tags" },
    { href: "/photos/albums", label: "Albums" },
  ];

  // The Timeline's address begins every other one, so only the longest match is current.
  const current = $derived(VIEWS.findLast(({ href }) => `${page.url.pathname}/`.startsWith(`${href}/`))?.href);
</script>

<div>
  <PageHeader icon={Camera} title="Photos" />
  <nav class="photo-views" aria-label="Photo views">
    {#each VIEWS as view (view.href)}
      <a href={view.href} aria-current={current === view.href ? "page" : undefined}>{view.label}</a>
    {/each}
  </nav>
</div>

<style>
  .photo-views {
    display: flex;
    gap: 0.25rem;
    overflow-x: auto;
    scrollbar-width: none;
  }

  .photo-views a {
    position: relative;
    flex: none;
    padding: 0.85rem 0.8rem;
    color: var(--color-text-muted);
    font-size: 0.93rem;
    font-weight: 500;
    line-height: 1;
    transition: color var(--duration-fast, 120ms);
  }

  .photo-views a:first-child {
    margin-left: -0.8rem;
  }

  .photo-views a:hover,
  .photo-views a[aria-current] {
    color: var(--color-text-primary);
  }

  .photo-views a[aria-current]::after {
    position: absolute;
    inset: auto 0.8rem 0.25rem;
    height: 2px;
    border-radius: 1px;
    background: var(--entity-accent);
    content: "";
  }
</style>
