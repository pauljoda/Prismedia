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
    Play,
    PlayCircle,
    History,
  } from "@lucide/svelte";
  import { buttonVariants, cn, Skeleton } from "@prismedia/ui-svelte";
  import type { EntityCard } from "$lib/api/entities";
  import { fetchEntityShelfCached } from "$lib/entities/shelf-cache";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";
  import { resolveEntityHref } from "$lib/entities/entity-routes";
  import { resolveShelfHrefs } from "$lib/entities/entity-route-resolver";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import EntityShelf from "$lib/components/entities/EntityShelf.svelte";
  import HomeSearchPins from "$lib/components/HomeSearchPins.svelte";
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

  const nsfw = useNsfw();
  const bulkEditor = useBulkEditor();

  let activityReady = $state(false);
  let sections: DashboardSection[] = $state(
    SECTION_DEFS.map((def) => ({ ...def, status: "pending", cards: [] })),
  );
  let continueCards: EntityThumbnailCard[] = $state([]);
  let recentCards: EntityThumbnailCard[] = $state([]);

  // The billboard always features the single most recent in-progress item so it
  // never disagrees with the Continue row beneath it (which carries on from the
  // second item). Cards without artwork get a material fallback backdrop.
  const heroCard = $derived(continueCards[0] ?? null);
  const continueRowCards = $derived(continueCards.slice(1));

  /** Progress fills in the featured item's own family paint, the same pair its card meter uses. */
  const heroAccent = $derived(heroCard ? entityAccentForKind(heroCard.entity.kind) : null);

  /**
   * One meter, or two when a Book keeps reading and listening separate: the billboard never merges
   * progress the server keeps apart.
   */
  const heroProgress = $derived.by(() => {
    if (!heroCard) return [];
    const meters: Array<{ label: string | null; percent: number }> = [];
    const reading = progressPercent(heroCard.progress);
    const listening = heroCard.separateProgress ? progressPercent(heroCard.listeningProgress) : 0;
    if (heroCard.separateProgress) {
      if (reading > 0) meters.push({ label: "Read", percent: reading });
      if (listening > 0) meters.push({ label: "Listened", percent: listening });
    } else if (reading > 0) {
      meters.push({ label: null, percent: reading });
    }
    return meters;
  });

  /** Lucide icon for the hero fallback backdrop, derived from the entity kind. */
  const heroFallbackIcon = $derived(
    heroCard ? entityKindIcon(heroCard.entity.kind) : PlayCircle,
  );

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
      : { ...sections[index], status: "loading" };

    try {
      const response = await read.fresh;
      sections[index] = { ...sections[index], status: "ready", cards: toCards(response.items) };
    } catch {
      if (!read.stale) {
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

  function progressPercent(value: number | null | undefined): number {
    return Math.round(Math.min(1, Math.max(0, typeof value === "number" ? value : 0)) * 100);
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
  <title>Dashboard — Prismedia</title>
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
      href={resolve("/settings/libraries")}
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
  <div class="space-y-10 -mx-3" class:pb-16={!showEmptySplash}>
    {#if heroCard?.href}
      <section class="px-3">
        <a
          href={resolve(heroCard.href as "/")}
          class="group relative block overflow-hidden rounded-xl border border-border-subtle"
          style:height="clamp(280px, 38vh, 420px)"
        >
          {#if heroCard.cover?.src}
            <!-- The artwork fills the entire banner; scrims keep the text legible.
                 This is the page's LCP image, so it loads eagerly at high priority. -->
            <img
              src={heroCard.cover.src}
              alt=""
              decoding="async"
              fetchpriority="high"
              class="absolute inset-0 h-full w-full object-cover"
            />
            <div
              class="absolute inset-0"
              style:background="linear-gradient(90deg, rgba(7,8,11,0.88) 0%, rgba(7,8,11,0.55) 35%, rgba(7,8,11,0.05) 70%)"
            ></div>
          {:else}
            <!-- No artwork: material gradient backdrop with a dim kind mark. -->
            {@const HeroIcon = heroFallbackIcon}
            <div
              class="absolute inset-0"
              style:background="linear-gradient(135deg, #202734 0%, #11161d 45%, #07080b 100%)"
            ></div>
            <HeroIcon
              aria-hidden="true"
              class="absolute right-[8%] top-1/2 hidden h-44 w-44 -translate-y-1/2 text-text-disabled opacity-25 md:block"
            />
          {/if}
          <div
            class="absolute inset-0"
            style:background="linear-gradient(180deg, rgba(7,8,11,0.25) 0%, rgba(7,8,11,0.55) 60%, rgba(7,8,11,0.92) 100%)"
          ></div>

          <div class="relative z-10 flex h-full max-w-2xl flex-col justify-end gap-3 p-5 sm:p-8">
            <p class="font-mono text-[11px] uppercase tracking-[0.25em] text-text-accent">
              Continue
            </p>
            <h1 class="text-2xl font-semibold leading-tight text-text-primary sm:text-4xl">
              {heroCard.entity.title}
            </h1>
            {#if heroCard.subtitle}
              <p class="text-sm text-text-muted">{heroCard.subtitle}</p>
            {/if}

            {#each heroProgress as meter (meter.label ?? "progress")}
              <div class="flex max-w-sm items-center gap-3">
                {#if meter.label}
                  <span class="w-16 font-mono text-[11px] uppercase tracking-[0.12em] text-text-muted">{meter.label}</span>
                {/if}
                <div class="h-1 w-full max-w-xs overflow-hidden rounded-xs bg-white/10">
                  <div
                    class="h-full rounded-xs"
                    style:width="{meter.percent}%"
                    style:background="linear-gradient(90deg, {heroAccent?.primary}, {heroAccent?.secondary})"
                  ></div>
                </div>
                <span class="font-mono text-[11px] tabular-nums text-text-muted">{meter.percent}%</span>
              </div>
            {/each}

            <div class="mt-1 flex items-center gap-3">
              <span
                class={cn(
                  buttonVariants({ variant: "primary", size: "md" }),
                  "pointer-events-none gap-2 px-5",
                )}
              >
                <Play class="h-4 w-4" />
                Resume
              </span>
            </div>
          </div>
        </a>
      </section>
    {/if}

    {#if continueRowCards.length > 0}
      <EntityShelf label="Continue" icon={PlayCircle} cards={continueRowCards} sizing="height" />
    {/if}
    {#key [nsfw.mode, bulkEditor.version]}
      <HomeSearchPins hideNsfw={nsfw.mode === "off"} />
    {/key}
    {#if recentCards.length > 0}
      <EntityShelf label="Recent" icon={History} cards={recentCards} sizing="height" />
    {/if}

    {#each sections as section (section.kind)}
      {#if section.status === "ready" && section.cards.length === 0}
        <!-- Loaded and empty: contribute nothing. -->
      {:else if section.status !== "ready"}
        <div use:lazySection={section.kind}>
          {@render shelfSkeleton(section.label, section.icon)}
        </div>
      {:else}
        <EntityShelf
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
