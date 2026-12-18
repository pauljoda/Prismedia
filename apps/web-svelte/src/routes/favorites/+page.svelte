<script lang="ts">
  import { page } from "$app/state";
  import { Heart, Sparkles, Star } from "@lucide/svelte";
  import { buttonVariants, cn } from "@prismedia/ui-svelte";
  import ManagePageHeader from "$lib/components/manage/ManagePageHeader.svelte";
  import DiscoveryShelves from "$lib/favorites/DiscoveryShelves.svelte";
  import { PERSONAL_VIEW } from "$lib/favorites/favorites";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import PersonalLibrary from "./PersonalLibrary.svelte";

  const tabs = [
    { label: "Favorites", key: PERSONAL_VIEW.favorites, href: "/favorites", icon: Heart },
    { label: "Rated", key: PERSONAL_VIEW.rated, href: `/favorites?view=${PERSONAL_VIEW.rated}`, icon: Star },
    { label: "Discover", key: PERSONAL_VIEW.discover, href: `/favorites?view=${PERSONAL_VIEW.discover}`, icon: Sparkles },
  ];
  const view = $derived(tabs.find(tab => tab.key === page.url.searchParams.get("view")) ?? tabs[0]);
  const nsfw = useNsfw();
  const session = useSession();
</script>

<svelte:head><title>{view.label} · Prismedia</title></svelte:head>

<section class="@container min-w-0 space-y-5 pb-8">
  <ManagePageHeader compactTitleHidden title="Favorites" icon={Heart} actionsClass="max-sm:w-full">
    {#snippet actions()}
      <nav aria-label="Personal library" class="surface-well flex w-full flex-wrap gap-1 p-1">
        {#each tabs as tab (tab.key)}
          <a href={tab.href} aria-current={view === tab ? "page" : undefined}
            class={cn(buttonVariants({ variant: view === tab ? "primary" : "ghost", size: "sm" }), "max-sm:flex-1")}>
            <tab.icon class="max-sm:hidden" />{tab.label}
          </a>
        {/each}
      </nav>
    {/snippet}
  </ManagePageHeader>
  {#key [view.key, nsfw.mode, session.user?.id]}
    {#if view.key === PERSONAL_VIEW.discover}
      <DiscoveryShelves hideNsfw={nsfw.mode === "off"} />
    {:else}
      <PersonalLibrary rated={view.key === PERSONAL_VIEW.rated} hideNsfw={nsfw.mode === "off"} />
    {/if}
  {/key}
</section>
