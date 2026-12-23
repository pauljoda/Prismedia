<script lang="ts">
  import { Ellipsis, History, Search, Settings, Sparkles } from "@lucide/svelte";
  import { page } from "$app/state";
  import { goto } from "$app/navigation";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import { Button, buttonVariants, cn, DropdownMenu } from "@prismedia/ui-svelte";
  import { isLibraryPath } from "$lib/nav/library-landing";
  import { jobNotices } from "$lib/jobs/job-notices.svelte";
  import JobNotifications from "./jobs/JobNotifications.svelte";
  import LibraryTabs from "./LibraryTabs.svelte";
  import { useAppChrome } from "$lib/stores/app-chrome.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import { useBulkEditor } from "$lib/entities/bulk-edit.svelte";
  import { useSearch } from "$lib/stores/search.svelte";
  import { getCanvasHeaderBreadcrumbItems } from "./canvas-header-breadcrumbs";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import LogoMark from "./LogoMark.svelte";
  import OverflowTicker from "./OverflowTicker.svelte";

  const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

  const SEGMENT_LABELS: Record<string, string> = {
    attention: "Needs attention",
    movies: "Movies",
    videos: "Videos",
    people: "People",
    urls: "Import from URL",
  };

  function segmentLabel(seg: string): string {
    const decoded = decodeURIComponent(seg);
    const mapped = SEGMENT_LABELS[decoded.toLowerCase()];
    if (mapped) return mapped;
    return decoded.charAt(0).toUpperCase() + decoded.slice(1);
  }

  const chrome = useAppChrome();
  const nsfw = useNsfw();
  const home = $derived(page.url.pathname === "/" && chrome.breadcrumbs.length === 0);

  const searching = $derived(page.url.pathname === "/search");
  const pathCrumbs = $derived.by(() => {
    const segments = page.url.pathname.split("/").filter(Boolean);
    return segments
      .filter((seg) => !UUID_RE.test(seg))
      .map((seg, i, arr) => ({
        label: segmentLabel(seg),
        href: "/" + segments.slice(0, i + 1).join("/"),
        isLast: i === arr.length - 1,
      }));
  });
  const crumbs = $derived(
    chrome.breadcrumbs.length > 0
      ? chrome.breadcrumbs.map((crumb, i) => ({
          label: crumb.label,
          href: crumb.href ?? "#",
          isLast: i === chrome.breadcrumbs.length - 1 || !crumb.href,
        }))
      : pathCrumbs,
  );
  const desktopCrumbItems = $derived(getCanvasHeaderBreadcrumbItems(crumbs, 3));
  const mobileCrumbItems = $derived(getCanvasHeaderBreadcrumbItems(crumbs, 1));

  const search = useSearch();
  const editor = useBulkEditor();
  const session = useSession();
  const notices = jobNotices();

  /** The bar is see-through at the top of a page and becomes a sheet once content slides under it. */
  let scrolled = $state(false);
  function watchScroll(node: HTMLElement) {
    const scroller = node.parentElement;
    const update = () => { scrolled = (scroller?.scrollTop ?? 0) > 12; };
    update();
    scroller?.addEventListener("scroll", update, { passive: true });
    return () => scroller?.removeEventListener("scroll", update);
  }

  let appleMod = $state(false);
  $effect(() => {
    appleMod = typeof navigator !== "undefined" && /Mac|iPhone|iPad/i.test(navigator.userAgent);
  });

  const searchShortcutKbd = $derived(appleMod ? "⌘K" : "Ctrl+K");
  const assistantShortcutKbd = $derived(appleMod ? "⌘J" : "Ctrl+J");
  const assistant = useAssistantSession();
  const assistantPage = $derived(page.url.pathname === "/assistant");

  /** Wide screens toggle the side panel; phones open the assistant page. */
  function openAssistant() {
    if (window.matchMedia("(min-width: 768px)").matches) assistant.toggle();
    else {
        assistant.context.carry(page.url.pathname, assistant.includeContext);
        void goto("/assistant");
      }
  }

  function resolveHref(href: string) {
    return href;
  }
</script>

{#snippet breadcrumbMenu(label: string, items: { label: string; href: string }[])}
  <DropdownMenu.Root>
    <DropdownMenu.Trigger
      class="relative flex size-control-xs shrink-0 pointer-coarse:after:absolute pointer-coarse:after:-inset-1.5 items-center justify-center rounded-xs text-text-muted transition-colors duration-fast hover:bg-surface-3 hover:text-text-primary"
      aria-label={label}
    >
      <Ellipsis class="size-4" />
    </DropdownMenu.Trigger>
    <DropdownMenu.Content align="start" class="w-56">
      <DropdownMenu.Group>
        {#each items as crumb (crumb.href)}
          <DropdownMenu.Item>
            {#snippet child({ props })}
              <a {...props} href={resolveHref(crumb.href)}>{crumb.label}</a>
            {/snippet}
          </DropdownMenu.Item>
        {/each}
      </DropdownMenu.Group>
    </DropdownMenu.Content>
  </DropdownMenu.Root>
{/snippet}

<header
  class:library={isLibraryPath(page.url.pathname)}
  class:raised={scrolled}
  class="canvas-header sticky top-0 z-40 flex shrink-0 items-center justify-between gap-3 px-gutter"
  {@attach watchScroll}
  style:height="var(--prismedia-canvas-header-height, 3.5rem)"
>
  <div class="flex min-w-0 flex-1 items-center gap-3">
    <a
      href="/"
      aria-label="Home"
      class={cn(
        "md:hidden relative flex size-8 shrink-0 after:absolute after:-inset-1.5 items-center justify-center rounded-sm",
        "text-text-muted hover:text-text-primary hover:bg-surface-2",
        "transition-colors duration-fast",
      )}
    >
      <LogoMark size={24} alt="" warm={nsfw.mode === "show"} />
    </a>
    {#if searching}
      <span class="font-heading text-2xl font-semibold">Search</span>
    {:else if isLibraryPath(page.url.pathname) && !chrome.breadcrumbs.length}
      <LibraryTabs path={page.url.pathname} fallback={crumbs.at(-1)?.label ?? ""} />
    {:else if home}
      <span class="font-heading text-lg font-semibold md:hidden">Prismedia</span>
    {:else}
    <nav class="hidden min-w-0 flex-1 items-center gap-1.5 overflow-hidden text-mono-sm sm:flex" aria-label="Breadcrumb">
      {#if crumbs.length === 0}
        <span class="truncate text-text-muted">Home</span>
      {:else}
        {#each desktopCrumbItems as item, i (`desktop-${item.kind}-${i}`)}
          {#if i > 0 && desktopCrumbItems[i - 1]?.kind !== "overflow"}
            <span class="shrink-0 text-text-disabled">/</span>
          {/if}
          <span class={cn("flex min-w-0 items-center", item.kind === "crumb" && item.isLast && "flex-1")}>
            {#if item.kind === "overflow"}
              {@render breadcrumbMenu(item.label, item.items)}
            {:else if item.isLast}
              <OverflowTicker text={item.label} class="text-text-primary" />
            {:else}
              <a
                href={resolveHref(item.href)}
                class="shrink-0 py-2 text-text-muted hover:text-text-primary transition-colors duration-fast"
              >
                {item.label}
              </a>
            {/if}
          </span>
          {#if item.kind === "overflow"}
            <span class="shrink-0 text-text-disabled">/</span>
          {/if}
        {/each}
      {/if}
    </nav>
    <nav class="flex min-w-0 flex-1 items-center gap-1 overflow-hidden text-mono-sm sm:hidden" aria-label="Breadcrumb">
      {#if mobileCrumbItems.length === 0}
        <span class="truncate text-text-muted">Home</span>
      {:else}
        {#each mobileCrumbItems as item, i (`${item.kind}-${i}`)}
          {#if i > 0 && mobileCrumbItems[i - 1]?.kind !== "overflow"}
            <span class="shrink-0 text-text-disabled">/</span>
          {/if}
          <span class={cn("flex min-w-0 items-center", item.kind === "crumb" && item.isLast && "flex-1")}>
            {#if item.kind === "overflow"}
              {@render breadcrumbMenu(item.label, item.items)}
            {:else if item.isLast}
              <OverflowTicker text={item.label} class="text-text-primary" />
            {:else}
              <a
                href={resolveHref(item.href)}
                class="shrink-0 py-2 text-text-muted hover:text-text-primary transition-colors duration-fast"
              >
                {item.label}
              </a>
            {/if}
          </span>
          {#if item.kind === "overflow"}
            <span class="shrink-0 text-text-disabled">/</span>
          {/if}
        {/each}
      {/if}
    </nav>
    {/if}
  </div>

  <div class="flex items-center gap-2">
    {#if session.isAdmin && editor.hasHistory}
      {@const label = editor.interrupted ? "Resume edit" : "Last edit"}
      <Button variant="ghost" size="sm" class="px-2 text-text-muted" aria-label={label} title={label}
        onclick={() => editor.reopen()}>
        <History class="size-4" /><span class="hidden sm:inline">{label}</span>
      </Button>
    {/if}
    {#if searching}
      <Button variant="ghost" size="sm" onclick={() => search.openPalette()}
        title={`Quick search (${searchShortcutKbd})`} aria-label="Open quick search">
        <span class="hidden sm:inline text-text-muted">Quick search</span>
        <Search class="size-4 sm:hidden" aria-hidden="true" />
        <kbd class="hidden tabular-nums text-xs text-text-secondary sm:inline">{searchShortcutKbd}</kbd>
      </Button>
    {:else}
      <Button variant="outline" size="sm"
        type="button"
        onclick={() => search.openPalette()}
        class={cn(
          "group w-9 cursor-text justify-center px-0 text-text-secondary sm:justify-between sm:px-3",
          home ? "sm:w-[min(30vw,24rem)]" : "sm:w-56",
        )}
        aria-label="Open search"
        title={`Search (${searchShortcutKbd})`}
      >
        <span class="flex items-center gap-2.5">
          <Search class="size-4" />
          <span class="hidden sm:inline">Search</span>
        </span>
        <kbd class="hidden font-body text-caption font-medium text-text-muted sm:inline">{searchShortcutKbd}</kbd>
      </Button>
    {/if}
    <!-- One sheet under the icons keeps them readable over any cut that reaches the corner. -->
    <div class="paper flex items-center rounded-sm bg-surface-2 shadow-card empty:hidden">
      {#if session.showsAssistant && !assistantPage}
        <Button variant="ghost" size="icon-sm" onclick={openAssistant}
          class={cn(assistant.open && "md:bg-surface-3 md:text-text-primary")}
          aria-label="Assistant" aria-pressed={assistant.open} title={`Assistant (${assistantShortcutKbd})`}>
          <Sparkles class="size-4" />
        </Button>
      {/if}
      {#if session.isAdmin && notices}
        <JobNotifications {notices} />
      {/if}
      {#if session.canManageServer}
        <a class={cn(buttonVariants({ variant: "ghost", size: "icon-sm" }), "hidden sm:inline-flex")} href="/settings" aria-label="Settings" title="Settings">
          <Settings class="size-4" />
        </a>
      {/if}
    </div>
  </div>

</header>


<style>
  .canvas-header::before {
    content: "";
    position: absolute;
    inset: 0;
    z-index: -1;
    background: var(--paper-grain) 0 0 / 256px var(--color-surface-1);
    box-shadow: var(--shadow-panel);
    opacity: 0;
    transition: opacity var(--duration-normal) var(--ease-default);
  }

  .canvas-header.raised::before {
    opacity: 1;
  }

  @media (max-width: 640px) {
    header.library { padding-inline: .7rem; gap: .4rem; }
    header.library > div { gap: .35rem; }
  }
  @media (max-width: 380px) {
    header { padding-inline: .5rem; gap: .25rem; }
    header > div { gap: .2rem; }
  }
  @media (max-width: 360px) {
    header.library { padding-inline: .35rem; gap: .2rem; }
    header.library > div { gap: .1rem; }
  }
</style>
