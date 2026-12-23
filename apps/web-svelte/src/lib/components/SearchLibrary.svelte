<script lang="ts">
  import { resolve } from "$app/paths";
  import { fetchEntityShelf } from "$lib/api/entities";
  import { ENTITY_LIST_SORT } from "$lib/api/generated/codes";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { libraryKinds, libraryLanding } from "$lib/nav/library-landing";
  import { ChevronDown } from "@lucide/svelte";
  import { buttonVariants, cn, DropdownMenu } from "@prismedia/ui-svelte";
  import { useNavCustomization } from "$lib/stores/nav-customization.svelte";
  import { appShellNavIconMap } from "./app-shell-nav-icon-map";

  const nav = useNavCustomization();
  const nsfw = useNsfw();
  const groups = $derived(nav.visibleSections.map(section => ({
    section,
    kinds: libraryKinds(section),
    remembered: section.items.find(item => item.href === nav.lastLibraryTabs.get(section.id))?.href,
  })));
  let populated = $state.raw<Set<string>>(new Set());

  // A single small sample per unresolved group keeps links synchronous even on a slow server.
  $effect(() => {
    const hideNsfw = nsfw.mode === "off";
    const controller = new AbortController();
    populated = new Set();
    for (const { kinds, remembered } of groups) {
      if (remembered || kinds.length < 2) continue;
      void fetchEntityShelf({
        kind: kinds.join(","), hideNsfw, limit: 6, sort: ENTITY_LIST_SORT.dateAdded,
      }, { signal: controller.signal }).then(({ items }) => {
        if (!controller.signal.aborted) populated = new Set([...populated, ...items.map(item => item.kind)]);
      }).catch(() => {
        // An unavailable preview leaves the ordinary library links usable.
      });
    }
    return () => controller.abort();
  });
</script>

{#if nav.visibleSections.length}
  <nav aria-label="Browse library">
    <h2>Library</h2>
    <div class="groups">
      {#each groups as { section, kinds, remembered } (section.id)}
        {@const Icon = appShellNavIconMap[section.items[0].icon]}
        {@const landing = kinds.length ? libraryLanding(section, remembered, populated) : null}
        {#snippet label()}
          {#if Icon}<Icon class="size-5 shrink-0" aria-hidden="true" />{/if}
          <span class="truncate">{section.label}</span>
        {/snippet}
        <div class="browse-group" style:--group-color={section.items[0].color}>
          {#if landing}
            <a href={resolve(landing.href as "/")} title={`Open ${landing.label}`}
              aria-label={`${section.label} · Open ${landing.label}`}>
              {@render label()}
            </a>
          {/if}
          <DropdownMenu.Root>
            <DropdownMenu.Trigger
              class={cn(buttonVariants({ variant: "ghost" }), "browse-trigger", landing && "split")}
              aria-label={landing ? `Choose destination in ${section.label}` : section.label}
              title={landing ? `All ${section.label} destinations` : section.label}
            >
              {#if !landing}{@render label()}{/if}
              <ChevronDown class="size-3.5 text-text-muted" />
            </DropdownMenu.Trigger>
            <DropdownMenu.Content align="start" class="w-56">
              <DropdownMenu.Group>
                {#each section.items as item (item.href)}
                  {@const ItemIcon = appShellNavIconMap[item.icon]}
                  <DropdownMenu.Item>
                    {#snippet child({ props })}
                      <a {...props} href={resolve(item.href as "/")} class="flex min-h-10 items-center gap-3 px-3">
                        {#if ItemIcon}<ItemIcon class="size-4" color={item.color} />{/if}
                        {item.label}
                      </a>
                    {/snippet}
                  </DropdownMenu.Item>
                {/each}
              </DropdownMenu.Group>
            </DropdownMenu.Content>
          </DropdownMenu.Root>
        </div>
      {/each}
    </div>
  </nav>
{/if}

<style>
  nav { container-type: inline-size; }
  h2 { font: 600 clamp(1.4rem, 2.3cqi, 2rem)/1.2 var(--font-heading); letter-spacing: -.025em; margin-bottom: 1rem; }
  .groups { display: grid; grid-template-columns: repeat(auto-fit,minmax(min(100%,8.4rem),1fr)); gap: .7rem; }
  .browse-group { display: flex; min-width: 0; background: var(--paper-grain) 0 0 / 256px var(--color-surface-2); border-radius: var(--radius-md); box-shadow: var(--shadow-card); }
  a, .groups :global(.browse-trigger) {
    display: flex; min-width: 0; flex: 1; justify-content: flex-start; align-items: center;
    gap: .5rem; font-size: 0.875rem; font-weight: 500; min-height: 3.75rem;
    padding: 0 .65rem; border-radius: var(--radius-sm);
  }
  a { padding-right: 0; }
  a:is(:hover, :focus-visible), .groups :global(.browse-trigger:hover), .groups :global(.browse-trigger[data-state="open"]) {
    background: var(--color-surface-2);
  }
  .groups :global(.browse-trigger.split) {
    flex: 0 0 2.25rem;
    justify-content: center;
    padding: 0;
    position: relative;
  }
  .groups :global(.browse-trigger.split)::before {
    content: "";
    position: absolute;
    left: 0;
    height: 1.2rem;
    width: 1px;
    background: var(--color-border-default);
  }
  .groups :global(.browse-trigger:not(.split) svg:last-child) { margin-left: auto; }
  .groups :global(:is(a, .browse-trigger:not(.split)) svg:first-child) { color: var(--group-color); }
  @container (min-width: 34rem) and (max-width: 63rem) {
    .groups { grid-template-columns: repeat(auto-fit,minmax(max(9.5rem,22%),1fr)); }
  }
  @container (max-width: 34rem) {
    .groups { grid-template-columns: repeat(2,minmax(0,1fr)); gap: .55rem; }
    a, .groups :global(.browse-trigger) { min-height: 3.35rem; }
    .groups :global(.browse-trigger.split) { flex-basis: 2.75rem; }
  }
</style>
