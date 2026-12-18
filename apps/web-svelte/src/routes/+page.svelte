<script lang="ts">
  import { useBulkEditor } from "$lib/entities/bulk-edit.svelte";
  import { resolve } from "$app/paths";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { ENTITY_LIST_SORT, ENTITY_LIST_STATUS, ENTITY_SORT_DIRECTION } from "$lib/api/generated/codes";
  import { onDestroy, onMount } from "svelte";
  import {
    Film,
    BookOpen,
    Clapperboard,
    Layers,
    Image as ImageIcon,
    BookCopy,
    Music,
    FolderOpen,
    Users,
    Building2,
    Tag,
    PlayCircle,
    History,
  } from "@lucide/svelte";
  import { buttonVariants, cn, Skeleton } from "@prismedia/ui-svelte";
  import type { EntityCard } from "$lib/api/entities";
  import { fetchEntityShelfCached } from "$lib/entities/shelf-cache";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import { createHomeGlow } from "$lib/entities/home-glow";
  import HomeActivity from "$lib/components/HomeActivity.svelte";
  import { featuredLimit, type HomeActivity as Activity } from "$lib/entities/home-activity";
  import { resolveEntityHref } from "$lib/entities/entity-routes";
  import { resolveShelfHrefs } from "$lib/entities/entity-route-resolver";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import EntityShelf from "$lib/components/entities/EntityShelf.svelte";
  import HomeSearchPins from "$lib/components/HomeSearchPins.svelte";
  import DiscoveryShelves from "$lib/favorites/DiscoveryShelves.svelte";
  import LogoMark from "$lib/components/LogoMark.svelte";
  import PrismediaLoadingMark from "$lib/components/PrismediaLoadingMark.svelte";

  type SectionStatus = "pending" | "loading" | "ready";
  interface SectionDef {
    kind: string;
    label: string;
    icon: typeof Film;
    href: string;
    /** Card width override for kinds whose artwork reads large at the shelf default. */
    itemWidth?: string;
  }

  interface DashboardSection extends SectionDef {
    status: SectionStatus;
    cards: EntityThumbnailCard[];
  }

  const SECTION_DEFS: SectionDef[] = [
    { kind: ENTITY_KIND.video, label: "Videos", icon: Film, href: "/videos" },
    { kind: ENTITY_KIND.movie, label: "Movies", icon: Clapperboard, href: "/movies" },
    { kind: ENTITY_KIND.videoSeries, label: "Series", icon: FolderOpen, href: "/series" },
    { kind: ENTITY_KIND.gallery, label: "Galleries", icon: Layers, href: "/galleries" },
    { kind: ENTITY_KIND.book, label: "Books", icon: BookOpen, href: "/books" },
    { kind: ENTITY_KIND.comicSeries, label: "Comics", icon: BookCopy, href: "/comics" },
    { kind: ENTITY_KIND.image, label: "Images", icon: ImageIcon, href: "/images" },
    { kind: ENTITY_KIND.audioLibrary, label: "Audio", icon: Music, href: "/audio" },
    { kind: ENTITY_KIND.person, label: "People", icon: Users, href: "/people" },
    // Studio plates match episode cards rather than the full-width poster shelf.
    { kind: ENTITY_KIND.studio, label: "Studios", icon: Building2, href: "/studios", itemWidth: "clamp(140px, 13vw, 176px)" },
    { kind: ENTITY_KIND.tag, label: "Tags", icon: Tag, href: "/tags" },
  ];

  // Cross-kind activity rows that lead the dashboard: pick up where you left off, then what you
  // most recently finished. Both lean on the server-side engagement status + recency ordering.
  const ACTIVITY_LIMIT = 20;
  const SECTION_LIMIT = 20;

  const { mount, glow, shelf } = createHomeGlow();
  const nsfw = useNsfw();
  const bulkEditor = useBulkEditor();

  let activityReady = $state(false);
  let sections: DashboardSection[] = $state(
    SECTION_DEFS.map((def) => ({ ...def, status: "pending", cards: [] })),
  );
  let continueCards: EntityThumbnailCard[] = $state([]);
  let recentCards: EntityThumbnailCard[] = $state([]);

  let featured = $state.raw<Activity[]>([]);
  const remainingActivity = $derived(continueCards.slice(featuredLimit));

  const allSectionsSettled = $derived(sections.every((s) => s.status === "ready"));
  const hasAnyContent = $derived(
    continueCards.length > 0 ||
      recentCards.length > 0 ||
      sections.some((s) => s.cards.length > 0),
  );
  const showEmptySplash = $derived(activityReady && allSectionsSettled && !hasAnyContent);

  let lastNsfwMode = $state(nsfw.mode);
  let sectionObserver: IntersectionObserver | null = null;

  onMount(() => {
    void loadActivity();
  });

  onDestroy(() => {
    sectionObserver?.disconnect();
    sectionObserver = null;
  });

  $effect(() => {
    if (nsfw.mode !== lastNsfwMode) {
      lastNsfwMode = nsfw.mode;
      activityReady = false;
      featured = [];
      recentCards = [];
      continueCards = [];
      void loadActivity();
      for (const section of sections) {
        if (section.status !== "pending") void loadSection(section.kind);
      }
    }
  });

  function toCards(items: EntityCard[], hrefs?: Map<string, string>): EntityThumbnailCard[] {
    return items.flatMap(item => {
      const href = hrefs ? hrefs.get(item.id) : resolveEntityHref(item.kind, item.id);
      return href ? [entityCardToThumbnailCard(item, href)] : [];
    });
  }

  let activityRequest = 0;
  async function loadActivity() {
    const request = ++activityRequest;
    const hideNsfw = nsfw.mode === "off";
    const continueRead = fetchEntityShelfCached({
      status: ENTITY_LIST_STATUS.inProgress,
      sort: ENTITY_LIST_SORT.lastActive,
      sortDirection: ENTITY_SORT_DIRECTION.descending,
      hideNsfw,
      limit: ACTIVITY_LIMIT,
    });
    const recentRead = fetchEntityShelfCached({
      status: ENTITY_LIST_STATUS.watched,
      sort: ENTITY_LIST_SORT.lastActive,
      sortDirection: ENTITY_SORT_DIRECTION.descending,
      hideNsfw,
      limit: ACTIVITY_LIMIT,
    });

    // Returning to the dashboard renders the last-known shelves instantly; the
    // background refresh replaces them the moment current data lands.
    let refreshed = false;
    async function publish(playing: EntityCard[], recent: EntityCard[], stale = false) {
      const hrefs = await resolveShelfHrefs([...playing, ...recent], hideNsfw);
      if (request !== activityRequest || (stale && refreshed)) return;
      refreshed = !stale;
      continueCards = toCards(playing, hrefs);
      featured = playing.flatMap(item => {
        const href = hrefs.get(item.id);
        return href ? [{ item, href }] : [];
      }).slice(0, featuredLimit);
      recentCards = toCards(recent, hrefs);
      activityReady = true;
    }
    if (continueRead.stale && recentRead.stale) {
      void publish(continueRead.stale.items, recentRead.stale.items, true);
    }

    const [continueItems, recentItems] = await Promise.all([
      continueRead.fresh
        .then((r) => r.items)
        .catch(() => (continueRead.stale?.items ?? []) as EntityCard[]),
      recentRead.fresh
        .then((r) => r.items)
        .catch(() => (recentRead.stale?.items ?? []) as EntityCard[]),
    ]);

    await publish(continueItems, recentItems);
    if (request !== activityRequest) return;

    // A library with no engagement yet is small or brand new: resolve every
    // section immediately so the empty-library splash can render decisively
    // instead of waiting on scroll-triggered loads that may never fire.
    if (continueCards.length === 0 && recentCards.length === 0) {
      for (const def of SECTION_DEFS) void loadSection(def.kind);
    }
  }

  async function loadSection(kind: string) {
    const mode = nsfw.mode;
    const index = sections.findIndex((s) => s.kind === kind);
    if (index < 0) return;

    const read = fetchEntityShelfCached({
      kind,
      sort: ENTITY_LIST_SORT.dateAdded,
      sortDirection: ENTITY_SORT_DIRECTION.descending,
      hideNsfw: nsfw.mode === "off",
      limit: SECTION_LIMIT,
    });
    sections[index] = read.stale
      ? { ...sections[index], status: "ready", cards: toCards(read.stale.items) }
      : { ...sections[index], status: "loading", cards: [] };

    try {
      const response = await read.fresh;
      if (mode !== nsfw.mode) return;
      sections[index] = { ...sections[index], status: "ready", cards: toCards(response.items) };
    } catch {
      if (!read.stale && mode === nsfw.mode) {
        sections[index] = { ...sections[index], status: "ready", cards: [] };
      }
    }
  }

  /**
   * Defers a section's fetch until its shell approaches the viewport, so the
   * dashboard's first paint only pays for the rows the user can actually see.
   */
  function lazySection(node: HTMLElement, kind: string) {
    sectionObserver ??= new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          if (!entry.isIntersecting) continue;
          sectionObserver?.unobserve(entry.target);
          const targetKind = (entry.target as HTMLElement).dataset.sectionKind;
          if (!targetKind) continue;
          const section = sections.find((s) => s.kind === targetKind);
          if (section?.status === "pending") void loadSection(targetKind);
        }
      },
      { rootMargin: "800px 0px" },
    );
    node.dataset.sectionKind = kind;
    sectionObserver.observe(node);
    return {
      destroy() {
        sectionObserver?.unobserve(node);
      },
    };
  }

</script>

{#snippet shelfSkeleton(label: string, Icon: typeof Film)}
  <section aria-hidden="true">
    <div class="flex items-center justify-between mb-4 px-3">
      <h2 class="text-lg font-semibold flex items-center gap-2 text-text-disabled">
        <Icon class="w-4.5 h-4.5" />
        {label}
      </h2>
    </div>
    <div class="flex gap-3 overflow-hidden pt-1 pb-5 px-3">
      {#each Array(7) as _, i (i)}
        <div class="flex-none" style:width="clamp(140px, 18vw, 220px)">
          <Skeleton class="aspect-video rounded-lg" />
          <Skeleton class="mt-2 h-3 w-3/4" />
        </div>
      {/each}
    </div>
  </section>
{/snippet}

<svelte:head>
  <title>Home · Prismedia</title>
</svelte:head>

{#snippet emptySplash()}
  <div class="min-h-[80vh] flex flex-col items-center justify-center text-center p-8">
    <div class="mb-8 opacity-80">
      <LogoMark size={96} alt="Prismedia — empty library" />
    </div>
    <h1 class="text-3xl font-bold text-text-primary mb-4">Your library is empty</h1>
    <p class="text-text-muted max-w-md mb-8">
      It looks like you haven't added any media yet. Head over to Settings to configure
      your library roots and start scanning.
    </p>
    <a
      href={resolve("/settings/[section]", { section: "libraries" })}
      class={cn(
        buttonVariants({ variant: "primary", size: "lg" }),
        "min-h-11 px-6 text-base font-semibold",
      )}
    >
      Configure library
    </a>
  </div>
{/snippet}

{#if !activityReady}
  <div class="min-h-[80vh] grid place-items-center">
    <PrismediaLoadingMark label="Loading your library" showLabel />
  </div>
{:else}
  <div class="home -mx-3" class:pb-16={!showEmptySplash}>
    <div class="atmosphere" aria-hidden="true" {@attach mount}></div>
    {#snippet shortcuts()}
      <nav class="flex flex-wrap items-center gap-2" aria-label="Your activity">
        <a href="/stats?view=continue" class={buttonVariants({ variant: "ghost", size: "detail" })}><PlayCircle />Manage Continue</a>
        <a href="/stats?view=history" class={buttonVariants({ variant: "ghost", size: "detail" })}><History />History</a>
      </nav>
    {/snippet}
    {#if featured.length}
      {#key nsfw.mode}
        <HomeActivity entries={featured} hideNsfw={nsfw.mode === "off"} onChange={loadActivity} {shortcuts} {glow} />
      {/key}
    {:else if !showEmptySplash}
      <div class="px-3">{@render shortcuts()}</div>
    {/if}
    {#key [nsfw.mode, bulkEditor.version]}
      <HomeSearchPins hideNsfw={nsfw.mode === "off"} />
    {/key}
    {#if remainingActivity.length}
      <div {@attach shelf}>
        <EntityShelf home href="/stats?view=continue" label="More in progress" icon={PlayCircle}
          cards={remainingActivity} sizing="height" itemAttachment={glow("shelf")} />
      </div>
    {/if}
    {#if recentCards.length > 0}
      <EntityShelf home href="/stats?view=history" label="Recent" icon={History} cards={recentCards} sizing="height" />
    {/if}

    <DiscoveryShelves home hideNsfw={nsfw.mode === "off"} />

    {#each sections as section (section.kind)}
      {#if section.status === "ready" && section.cards.length === 0}
        <!-- Loaded and empty: contribute nothing. -->
      {:else if section.status !== "ready"}
        <div use:lazySection={section.kind}>
          {@render shelfSkeleton(section.label, section.icon)}
        </div>
      {:else}
        <EntityShelf home
          label={section.label}
          icon={section.icon}
          cards={section.cards}
          href={section.href}
          itemWidth={section.itemWidth}
        />
      {/if}
    {/each}
  </div>
  {#if showEmptySplash}{@render emptySplash()}{/if}
{/if}


<style>
  .home { position: relative; isolation: isolate; --home-inset: 1.25rem; display: flex; flex-direction: column; gap: clamp(1.5rem, 2.3vw, 2.5rem); min-width: 0; }
  .atmosphere {
    position: absolute; inset: -1.25rem -.5rem 0; z-index: -1;
    min-height: calc(100dvh - var(--prismedia-canvas-header-height, 0px) - var(--home-nav-height, 0px));
    container-type: inline-size; overflow: clip; pointer-events: none;
  }
  .atmosphere:empty { display: none; }
  @media (width < 48rem) {
    .atmosphere { --home-nav-height: var(--prismedia-mobile-nav-height, 0px); }
  }
  .atmosphere :global(span) {
    position: absolute; translate: -50% -50%; opacity: 0;
    width: calc(var(--art-width) * 2 + 42cqi); height: calc(var(--art-height) * 2 + 66dvh);
    background: radial-gradient(ellipse closest-side, var(--primary), transparent);
    mask-image: linear-gradient(rgb(0 0 0 / 28%) 60%, transparent);
    transition: opacity var(--duration-moderate) ease-out;
  }
  .atmosphere :global(.backdrop), .atmosphere :global(.cover) {
    width: calc(var(--art-width) + 125cqi); height: calc(var(--art-height) + 160dvh);
    background: radial-gradient(ellipse closest-side, var(--primary), transparent 94%),
      radial-gradient(ellipse 33% 35% at 66% 63%, var(--secondary), transparent);
    mask-image: linear-gradient(rgb(0 0 0 / 42%) 48%, transparent 98%);
  }
  .atmosphere :global(.shelf) {
    mask-image: linear-gradient(rgb(0 0 0 / 21%) 60%, transparent);
    width: calc(var(--art-width) * 2.8); height: calc(var(--art-height) + 54dvh);
  }
  @media (prefers-reduced-motion: reduce) {
    .atmosphere:empty { display: none; }
  @media (width < 48rem) {
    .atmosphere { --home-nav-height: var(--prismedia-mobile-nav-height, 0px); }
  }
  .atmosphere :global(span) { transition: none; }
  }
</style>
