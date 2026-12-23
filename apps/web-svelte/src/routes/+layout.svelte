<script lang="ts">
  import "../app.css";

  import { afterNavigate, beforeNavigate, goto, onNavigate } from "$app/navigation";
  import { page } from "$app/state";
  import { onDestroy, onMount, tick, untrack } from "svelte";
  import type { Snapshot } from "@sveltejs/kit";
  import { cn } from "@prismedia/ui-svelte";
  import { EntityArtworkTransition, provideEntityArtworkTransition } from "$lib/motion/entity-artwork-transition";
  import Sidebar from "$lib/components/Sidebar.svelte";
  import BulkEditDialog from "$lib/components/entities/BulkEditDialog.svelte";
  import { provideBulkEditor } from "$lib/entities/bulk-edit.svelte";
  import { JobNotices, provideJobNotices } from "$lib/jobs/job-notices.svelte";
  import CanvasHeader from "$lib/components/CanvasHeader.svelte";
  import MobileNav from "$lib/components/MobileNav.svelte";
  import CommandPalette from "$lib/components/CommandPalette.svelte";
  import AudioVidStackPlayer from "$lib/components/AudioVidStackPlayer.svelte";
  import AssistantPanel from "$lib/components/assistant/AssistantPanel.svelte";
  import { provideAssistantContext } from "$lib/assistant/assistant-context.svelte";
  import { provideAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import { provideSession } from "$lib/stores/session.svelte";

  import { type NsfwMode, parseNsfwModeCookie } from "$lib/nsfw/cookie";
  import { provideNsfw } from "$lib/nsfw/store.svelte";
  import { browser } from "$app/env";
  import { provideAppChrome } from "$lib/stores/app-chrome.svelte";
  import { isLibraryPath } from "$lib/nav/library-landing";
  import { provideNavCustomization } from "$lib/stores/nav-customization.svelte";
  import { MAIN_SCROLL_TOP_EVENT } from "$lib/stores/main-scroll";
  import { providePageSnapshots, type AppPageSnapshot } from "$lib/stores/page-snapshots.svelte";
  import { provideSearch } from "$lib/stores/search.svelte";
  import { paperForPath } from "$lib/entities/entity-paper";
  import { AUDIO_PLAYBACK_SAVE_EVENT, provideAudioPlayback } from "$lib/stores/audio-playback.svelte";
  import {
    fetchMusicPlayerState,
    saveMusicPlayerProgress,
    saveMusicPlayerState,
    type PersistMusicPlayerState,
  } from "$lib/api/music-player-state";

  function readNsfwCookie(): NsfwMode | null {
    if (!browser) return null;
    const match = document.cookie.match(/(?:^|;\s*)prismedia-nsfw-mode=([^;]*)/);
    return match ? parseNsfwModeCookie(decodeURIComponent(match[1])) : null;
  }

  const defaultLayoutData: Required<
    Pick<App.PageData, "initialNsfwMode" | "initialCollapsed">
  > = {
    initialNsfwMode: readNsfwCookie() ?? "off",
    initialCollapsed: false,
  };

  let { data, children: pageContent } = $props();
  const layoutData = $derived({ ...defaultLayoutData, ...data });

  // Wire all context providers once at the root. Session comes first so downstream
  // stores (NSFW cap, nav gating) can consume it. The stores themselves attach
  // keyboard listeners (Cmd+K, ⌘⇧Z) via $effect.root on client boot.
  // svelte-ignore state_referenced_locally -- the session seeds once per boot; auth
  // transitions always use full-page navigations, so live tracking is unnecessary.
  const session = provideSession({
    user: data.user ?? null,
    needsSetup: data.needsSetup ?? false,
  });

  // The login page and setup wizard render bare (no sidebar, header, nav, or player):
  // they are the app's front door and must never flash the authenticated shell.
  const bareShell = $derived(
    page.url.pathname === "/login" || page.url.pathname.startsWith("/setup"),
  );
  // The native app owns navigation chrome for its embedded administration surface.
  // sessionStorage keeps this presentation across ordinary in-app route links.
  const embeddedStorageKey = "prismedia-native-content";
  const embeddedShell = $derived(
    browser && (page.url.searchParams.has("nativeContent")
      || window.sessionStorage.getItem(embeddedStorageKey) === "1"),
  );
  $effect(() => {
    if (!browser || !page.url.searchParams.has("nativeContent")) return;
    window.sessionStorage.setItem(embeddedStorageKey, "1");
  });
  const downloadsWorkspace = $derived(page.url.pathname === "/downloads");
  const artworkTransition = new EntityArtworkTransition();
  provideEntityArtworkTransition(artworkTransition);
  onNavigate((navigation) => artworkTransition.navigate(navigation));
  onDestroy(() => artworkTransition.dispose());

  // Pages are complete on their first frame. One reached through history also skips its cards' arrival.
  let returned = $state(false);
  // Folds and tabs move only once someone has worked the page, never because it was drawn with them open.
  let untouched = $state(true);
  beforeNavigate(({ type }) => {
    returned = type === "popstate";
    untouched = true;
  });

  // Defense-in-depth for client-side navigations after boot: the root load guard only
  // runs on full loads, so mid-session transitions check the in-memory session.
  beforeNavigate((navigation) => {
    const path = navigation.to?.url.pathname;
    if (!path) return;
    if (session.status === "needs-setup" && !path.startsWith("/setup")) {
      navigation.cancel();
      void goto("/setup");
    } else if (session.status === "anonymous" && path !== "/login" && !path.startsWith("/setup")) {
      navigation.cancel();
      void goto(`/login?returnTo=${encodeURIComponent(path)}`);
    }
  });

  const nsfw = provideNsfw(() => ({
    initialMode: readNsfwCookie() ?? layoutData.initialNsfwMode ?? "off",
    allowed: session.allowNsfw,
  }));
  const notices = new JobNotices(() => nsfw.mode === "off");
  provideJobNotices(notices);
  const assistantContext = provideAssistantContext();
  const assistant = provideAssistantSession(assistantContext, () => nsfw.mode === "show" && session.allowNsfw);
  let privacyScope: string | null = null;
  $effect(() => {
    // Never carry a private target label or conversation across account or visibility changes.
    const scope = `${session.user?.id ?? ""}|${session.isAdmin}|${session.allowNsfw}|${nsfw.mode}`;
    const changed = privacyScope !== null && privacyScope !== scope;
    privacyScope = scope;
    untrack(() => {
      notices.reset();
      if (changed) assistant.reset();
    });
  });
  const assistantPage = $derived(page.url.pathname === "/assistant" || page.url.pathname.startsWith("/assistant/"));
  /** The panel's chosen width, never crowding the page below a usable canvas. */
  const assistantWidth = $derived(`min(${assistant.width}px, max(340px, 100vw - 560px))`);
  afterNavigate(({ to }) => {
    if (!to?.url.pathname.startsWith("/assistant")) assistantContext.clearCarried();
  });
  const assistantPanelOpen = $derived(session.ai?.enabled && assistant.open && !assistantPage);
  $effect(() => {
    if (session.ai?.enabled === false) untrack(() => {
      if (assistant.open) assistant.setOpen(false);
      assistant.reset();
    });
  });
  onMount(() => {
    const refresh = () => { if (!document.hidden && session.status === "authed") void session.refreshAi(); };
    refresh();
    document.addEventListener("visibilitychange", refresh);
    const timer = setInterval(refresh, 30000);
    return () => {
      clearInterval(timer);
      document.removeEventListener("visibilitychange", refresh);
    };
  });
  onMount(() => {
    // ⌘J / Ctrl+J opens the assistant: the side panel on wide screens, its page on phones.
    const handler = (event: KeyboardEvent) => {
      if (event.key.toLowerCase() !== "j" || !(event.metaKey || event.ctrlKey) || event.altKey || event.shiftKey) return;
      if (session.status !== "authed" || !session.ai?.enabled) return;
      event.preventDefault();
      if (window.matchMedia("(min-width: 768px)").matches) assistant.toggle();
      else {
        assistant.context.carry(page.url.pathname, assistant.includeContext);
        void goto("/assistant");
      }
    };
    window.addEventListener("keydown", handler, true);
    return () => window.removeEventListener("keydown", handler, true);
  });
  const editor = provideBulkEditor(() => nsfw.mode === "off");
  onMount(() => {
    if (session.isAdmin && session.user) editor.restore(session.user.id);
  });
  // A privacy shortcut can fire even with a preview open or still loading.
  let previousMode = nsfw.mode;
  $effect(() => {
    if (nsfw.mode === previousMode || editor.busy) return;
    previousMode = nsfw.mode;
    if (editor.visible && !editor.isResult) editor.close();
  });
  const chrome = provideAppChrome(() => layoutData.initialCollapsed);
  const navigation = provideNavCustomization();
  provideSearch();
  const playback = provideAudioPlayback();
  let mainScroller = $state<HTMLElement | null>(null);
  // Embedded pages scroll the document, so scroll-to-top and restoration act on it. They also lay out
  // edge to edge under the native bars and pad themselves by the safe area.
  $effect(() => {
    if (!embeddedShell) return;
    mainScroller = document.scrollingElement as HTMLElement | null;
    const viewport = document.querySelector<HTMLMetaElement>('meta[name="viewport"]');
    if (viewport && !viewport.content.includes("viewport-fit")) viewport.content += ", viewport-fit=cover";
  });
  let musicPlayerPersistenceReady = $state(false);
  let lastMusicPlayerSnapshot = "";
  let lastMusicPlayerTimeSnapshot = "";
  let musicPlayerPersistence = Promise.resolve();

  function musicPlayerState(): PersistMusicPlayerState {
    return {
      queueTrackIds: playback.queue.map((track) => track.id),
      order: playback.order,
      position: playback.position,
      // The clock has its own progress checkpoint. Its ticks must not continually
      // restart the debounce that persists a queue edit while audio is playing.
      currentTime: untrack(() => playback.currentTime),
      playing: playback.playIntent,
      shuffle: playback.shuffle,
      repeat: playback.repeat,
      volume: playback.volume,
      muted: playback.muted,
      collapsed: playback.collapsed,
      collapsedSide: playback.collapsedSide,
      context: playback.context,
    };
  }

  function musicPlayerSnapshotFromState(state: PersistMusicPlayerState): string {
    return JSON.stringify({
      queueTrackIds: state.queueTrackIds,
      order: state.order,
      shuffle: state.shuffle,
      repeat: state.repeat,
      volume: state.volume,
      muted: state.muted,
      collapsed: state.collapsed,
      collapsedSide: state.collapsedSide,
      context: state.context,
    });
  }

  function musicPlayerSnapshot(): string {
    return musicPlayerSnapshotFromState(musicPlayerState());
  }

  function musicPlayerTimeSnapshotFromState(state: PersistMusicPlayerState): string {
    const queueIndex = state.order[state.position];
    return JSON.stringify({
      currentTrackId: queueIndex === undefined ? null : state.queueTrackIds[queueIndex] ?? null,
      position: state.position,
      currentTime: Math.floor(state.currentTime),
      playing: state.playing,
    });
  }

  function persistMusicPlayerState() {
    if (!musicPlayerPersistenceReady) return;
    const state = musicPlayerState();
    lastMusicPlayerSnapshot = musicPlayerSnapshotFromState(state);
    lastMusicPlayerTimeSnapshot = musicPlayerTimeSnapshotFromState(state);
    enqueueMusicPlayerPersistence(() => saveMusicPlayerState(state));
  }

  function persistMusicPlayerProgress() {
    if (!musicPlayerPersistenceReady || playback.queue.length === 0) return;
    const state = musicPlayerState();
    lastMusicPlayerTimeSnapshot = musicPlayerTimeSnapshotFromState(state);
    enqueueMusicPlayerPersistence(() => saveMusicPlayerProgress(state));
  }

  function enqueueMusicPlayerPersistence(operation: () => Promise<void>) {
    musicPlayerPersistence = musicPlayerPersistence
      .catch(() => undefined)
      .then(operation)
      .catch(() => undefined);
  }

  function persistMusicPlayerEvent() {
    if (!musicPlayerPersistenceReady) return;
    const state = musicPlayerState();
    if (musicPlayerSnapshotFromState(state) !== lastMusicPlayerSnapshot) {
      persistMusicPlayerState();
      return;
    }
    // Progress is saved as the listening checkpoint. A restored player that has not moved since its
    // last save must not re-send its old position, or it would overwrite newer progress from another
    // device whenever this page hides.
    persistMusicPlayerTimeIfChanged();
  }

  function persistMusicPlayerTimeIfChanged() {
    if (!musicPlayerPersistenceReady || playback.queue.length === 0) return;
    const state = musicPlayerState();
    const snapshot = musicPlayerTimeSnapshotFromState(state);
    if (snapshot === lastMusicPlayerTimeSnapshot) return;
    persistMusicPlayerProgress();
  }

  function scrollMainToTop() {
    void tick().then(() => {
      mainScroller?.scrollTo({ top: 0, left: 0 });
    });
  }

  afterNavigate(({ from, to, type }) => {
    if (type === "link" && to && isLibraryPath(to.url.pathname)) {
      navigation.rememberLibraryTab(to.url.pathname);
    }
    if (!from?.url || !to?.url || type === "popstate") return;
    if (from.url.pathname === to.url.pathname) return;
    scrollMainToTop();
  });

  onMount(() => {
    window.addEventListener(MAIN_SCROLL_TOP_EVENT, scrollMainToTop);
    window.addEventListener(AUDIO_PLAYBACK_SAVE_EVENT, persistMusicPlayerEvent);
    window.addEventListener("pagehide", persistMusicPlayerEvent);
    const timePersistInterval = window.setInterval(persistMusicPlayerTimeIfChanged, 5000);
    const controller = new AbortController();
    // Music-player persistence needs a session; pre-login boots (login/setup) skip it.
    if (session.status === "authed") {
      void fetchMusicPlayerState(controller.signal)
        .then((state) => playback.restore(state))
        .catch(() => {})
        .finally(() => {
          const state = musicPlayerState();
          lastMusicPlayerSnapshot = musicPlayerSnapshotFromState(state);
          lastMusicPlayerTimeSnapshot = musicPlayerTimeSnapshotFromState(state);
          musicPlayerPersistenceReady = true;
        });
    }

    return () => {
      controller.abort();
      window.removeEventListener(MAIN_SCROLL_TOP_EVENT, scrollMainToTop);
      window.removeEventListener(AUDIO_PLAYBACK_SAVE_EVENT, persistMusicPlayerEvent);
      window.removeEventListener("pagehide", persistMusicPlayerEvent);
      window.clearInterval(timePersistInterval);
    };
  });

  $effect(() => {
    if (!musicPlayerPersistenceReady) return;
    const snapshot = musicPlayerSnapshot();
    if (snapshot === lastMusicPlayerSnapshot) return;

    const timeout = window.setTimeout(() => {
      persistMusicPlayerState();
    }, 350);

    return () => window.clearTimeout(timeout);
  });

  function restoreMainScroller(snapshot: { top: number; left: number }) {
    void tick().then(() => {
      let tries = 0;
      const run = () => {
        const scroller = mainScroller;
        if (!scroller) return;
        scroller.scrollTo({ top: snapshot.top, left: snapshot.left });
        tries += 1;
        const canReachTarget =
          snapshot.top <= 0 ||
          scroller.scrollTop >= snapshot.top ||
          scroller.scrollHeight - scroller.clientHeight >= snapshot.top;
        if (!canReachTarget && tries < 20) requestAnimationFrame(run);
      };
      requestAnimationFrame(run);
    });
  }

  const pageSnapshots = providePageSnapshots({
    captureScroll: () => ({
      top: mainScroller?.scrollTop ?? 0,
      left: mainScroller?.scrollLeft ?? 0,
    }),
    restoreScroll: restoreMainScroller,
  });

  export const snapshot: Snapshot<AppPageSnapshot> = {
    capture: () => pageSnapshots.capture(),
    restore: (saved) => pageSnapshots.restore(saved),
  };

  const bottomDockPadding = $derived(
    chrome.bottomDockInsetPx > 0 ? `${chrome.bottomDockInsetPx + 16}px` : "0px",
  );

  // The floating-player inset changes the scroll container's bottom padding, which
  // viewport-fitting components (e.g. EntityGrid) read on resize. A padding-only
  // change doesn't trip their ResizeObserver, so nudge a re-measure when it changes.
  $effect(() => {
    void chrome.bottomDockInsetPx;
    if (!browser) return;
    window.dispatchEvent(new Event("resize"));
  });
</script>

<svelte:window onpointerdowncapture={() => untouched = false} onkeydowncapture={() => untouched = false} />

{#if bareShell}
  {@render pageContent()}
{:else if embeddedShell}
  <!--
    The native app's WebView owns scrolling for embedded pages: the document is the only scroller, so
    every drag (including one that starts on a button) moves the page, and no inner fixed-height box can
    slide away from its own content under the WebView's safe-area insets.
  -->
  <div class="native-status-scrim" aria-hidden="true"></div>
  <main data-native-content>
    {@render pageContent()}
  </main>
{:else}
  <div
    class="flex min-h-dvh"
    data-untouched={untouched || undefined}
    style:--prismedia-canvas-header-height="3.5rem"
    style:--prismedia-bottom-dock-padding={bottomDockPadding}
    style:--prismedia-mobile-nav-height="calc(3.65rem + max(1.25rem, env(safe-area-inset-bottom, 0px)))"
    style:--prismedia-mobile-bottom-clearance="calc(3.65rem + max(1.25rem, env(safe-area-inset-bottom, 0px)) + var(--prismedia-bottom-dock-padding))"
    style:--prismedia-desktop-bottom-clearance="var(--prismedia-bottom-dock-padding)"
    style:--prismedia-assistant-width={assistantWidth}
    style:--prismedia-assistant-inset={assistantPanelOpen ? assistantWidth : "0px"}
  >
    <!-- Desktop sidebar -->
    <div class="hidden md:block">
      <Sidebar collapsed={chrome.sidebarCollapsed} onToggle={() => chrome.toggleSidebar()} />
    </div>

    <main
      bind:this={mainScroller}
      style={paperForPath(page.url.pathname)?.style}
      class={cn(
        "flex min-w-0 flex-1 flex-col transition-[margin-left] duration-moderate",
        "h-[calc(100dvh-var(--prismedia-mobile-nav-height))] [scrollbar-gutter:stable] md:h-dvh",
        downloadsWorkspace ? "overflow-hidden" : "overflow-y-auto",
        chrome.sidebarCollapsed ? "md:ml-14" : "md:ml-60",
        assistantPanelOpen && "md:mr-[var(--prismedia-assistant-width)]",
      )}
      style:transition-timing-function="var(--ease-mechanical)"
      style:padding-bottom="var(--prismedia-bottom-dock-padding)"
    >
      <CanvasHeader />
      <div data-returned={returned || undefined} class={cn("flex-1 p-gutter", downloadsWorkspace && "min-h-0 overflow-hidden")}>
        {#if assistantPage && !session.ai?.enabled}
          <div class="mx-auto max-w-lg py-16 text-center text-sm text-text-secondary" role="status">
            {#if session.aiError}Couldn’t load AI availability.
            {:else if session.ai}AI is off for this server. {#if session.isAdmin}<a class="underline" href="/settings/assistant">Assistant settings</a>{/if}
            {:else}Checking AI availability…{/if}
          </div>
        {:else}
          {@render pageContent()}
        {/if}
      </div>
    </main>

    {#if assistantPanelOpen}
      {#key assistant.privacyRevision}<AssistantPanel />{/key}
    {/if}
    <MobileNav />
    <CommandPalette />
    {#if session.isAdmin && editor.visible}
      <BulkEditDialog {editor} onClose={() => editor.close()} />
    {/if}
    <AudioVidStackPlayer />
  </div>
{/if}
