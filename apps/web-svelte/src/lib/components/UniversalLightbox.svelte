<script lang="ts">
  import { ChevronLeft, ChevronRight, Minimize } from "@lucide/svelte";
  import { browser } from "$app/environment";
  import { onMount, untrack, type Snippet } from "svelte";
  import { Button, Dialog, cn } from "@prismedia/ui-svelte";
  import { getCapability, getThumbnailUrl } from "$lib/api/capabilities";
  import { positiveNumberValue } from "$lib/utils/format";
  import { createNavigationKeyHandler } from "$lib/keyboard/navigation-keyboard";
  import { CAPABILITY_KIND, ENTITY_KIND } from "$lib/entities/entity-codes";
  import { PLAYBACK_MODE } from "$lib/api/generated/codes";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import PictureFilterMenu from "./PictureFilterMenu.svelte";
  import PictureFilter from "./PictureFilter.svelte";
  import { PictureFilters } from "./picture-filters.svelte";
  import NsfwBlur from "./nsfw/NsfwBlur.svelte";
  import UniversalLightboxChrome from "./UniversalLightboxChrome.svelte";
  import VideoPlayer, { type VideoPlayerHandle } from "./VideoPlayer.svelte";
  import {
    buildLightboxImageSources,
    buildLightboxPreloadSources,
    buildLightboxVideoSources,
    isLightboxVideoCapable,
    type UniversalLightboxEntity,
  } from "./universal-lightbox-media";

  interface Props {
    entities: UniversalLightboxEntity[];
    initialIndex: number;
    onClose: () => void;
    onIndexChange?: (index: number) => void;
    onRatingChange?: (entityId: string, rating: number | null) => void;
    detailsContent?: Snippet<[UniversalLightboxEntity]>;
    /** Position of the first entity in a longer list, for the counter. */
    counterStart?: number;
    /** Length of the longer list the entities are part of, for the counter. */
    counterTotal?: number;
    /** Whether stepping past the last entity returns to the first. */
    loop?: boolean;
    sharedKey?: string;
    showRatingControls?: boolean;
  }

  interface WarmedImageDimensions {
    width: number;
    height: number;
  }

  let {
    entities,
    initialIndex,
    onClose,
    onIndexChange,
    onRatingChange,
    detailsContent,
    counterStart = 0,
    counterTotal,
    loop = true,
    showRatingControls = true,
  }: Props = $props();

  const MIN_SCALE = 0.3;
  const MAX_SCALE = 8;
  const DOUBLE_TAP_MS = 300;

  let navigationRoot = $state<HTMLDivElement | null>(null);
  // The current entity, not its position, is what the viewer holds on to: a host may add entities on
  // either side while it is open. The last position stands in when the current entity is removed.
  let currentId = $state(untrack(() => entities[initialIndex]?.id));
  let lastIndex = untrack(() => initialIndex);
  const index = $derived.by(() => {
    const found = entities.findIndex((entity) => entity.id === currentId);
    return found >= 0 ? found : Math.max(0, Math.min(untrack(() => lastIndex), entities.length - 1));
  });
  let scale = $state(1);
  let translateX = $state(0);
  let translateY = $state(0);
  let fitScale = $state(1);
  let infoOpen = $state(false);
  let ready = $state(false);
  let naturalW = $state(0);
  let naturalH = $state(0);
  let ratingOverrides = $state<Record<string, number | null>>({});
  let stageEl: HTMLDivElement | undefined = $state();
  let imageEl: HTMLImageElement | undefined = $state();
  let nativeVideoEl: HTMLVideoElement | undefined = $state();
  let videoPlayerHandle: VideoPlayerHandle | undefined = $state();
  let videoMuted = $state(true);
  let videoReady = $state(false);
  let videoIntrinsicW = $state(0);
  let videoIntrinsicH = $state(0);
  let warmedImages = $state<Record<string, WarmedImageDimensions>>({});
  let imageSourceIndex = $state(0);
  let imageSourcesExhausted = $state(false);
  let stripThumbEls: Array<HTMLButtonElement | undefined> = $state([]);
  let pointerStart: { x: number; y: number; t: number } | null = null;
  let panning = $state(false);
  let immersive = $state(false);
  const touches = new Map<number, PointerEvent>();
  let pendingTap: ReturnType<typeof setTimeout> | undefined;

  let activeMediaKey: string | null = null;
  let activeEntityId: string | null = null;
  const pendingImageWarmers = new Map<string, HTMLImageElement>();
  // When a swipe over a video is consumed as navigation/dismiss, the browser
  // still fires a trailing click that would otherwise toggle play. This flag
  // lets a capture-phase click handler swallow exactly that one click.
  let suppressStageClick = false;

  const current = $derived(entities[index] ?? null);
  const nsfw = useNsfw();
  const filters = new PictureFilters(() => current?.id, () => nsfw.mode === "off");
  let pictureFilter = $state("");
  const currentTechnical = $derived(current ? getCapability(current.capabilities, CAPABILITY_KIND.technical) : null);
  const currentRating = $derived.by(() => {
    if (!current) return null;
    const override = ratingOverrides[current.id];
    if (override !== undefined) return override;
    const rating = getCapability(current.capabilities, CAPABILITY_KIND.rating)?.value ?? current.rating ?? null;
    return rating == null ? null : Number(rating);
  });
  const currentImageSources = $derived(current ? buildLightboxImageSources(current) : []);
  const currentImageSource = $derived(currentImageSources[imageSourceIndex] ?? null);
  const isCurrentVideo = $derived(current ? isLightboxVideoCapable(current) : false);
  const currentVideoSources = $derived(current ? buildLightboxVideoSources(current, { preferOriginal: true }) : []);
  const primaryVideoSource = $derived(currentVideoSources[0] ?? null);
  const usesNativeAnimatedVideo = $derived(current?.kind === ENTITY_KIND.image && isCurrentVideo);
  const currentMediaKey = $derived(current ? `${current.id}:${currentImageSource?.src ?? primaryVideoSource?.src ?? ""}` : null);
  const hasCurrentVideoPlayback = $derived(Boolean(isCurrentVideo && currentVideoSources.length > 0));
  const primaryVideoCodec = $derived(primaryVideoSource?.quality === "original" ? currentTechnical?.codec : null);
  const currentVideoFit = $derived.by(() => {
    const width =
      positiveNumberValue(currentTechnical?.width) ??
      positiveNumberValue(videoIntrinsicW) ??
      positiveNumberValue(current?.initialAspectRatio?.width);
    const height =
      positiveNumberValue(currentTechnical?.height) ??
      positiveNumberValue(videoIntrinsicH) ??
      positiveNumberValue(current?.initialAspectRatio?.height);
    if (!width || !height) return null;

    return {
      aspectRatio: `${width} / ${height}`,
      widthToHeightRatio: width / height,
    };
  });
  const fallbackPoster = $derived(current?.coverUrl ?? undefined);
  const preloadSources = $derived(buildLightboxPreloadSources(entities, index, { preferOriginal: true }));
  const preloadImageSources = $derived(
    preloadSources.filter((source) => source.as === "image").map((source) => source.src),
  );
  const total = $derived(counterTotal ?? entities.length);
  const counterText = $derived(total > 1 ? `${counterStart + index + 1} / ${total}` : "");
  const canOpenDetails = $derived(Boolean(detailsContent && current));
  const hideControls = $derived(immersive && !infoOpen && !isCurrentVideo);
  const downloadHref = $derived(currentImageSource?.src ?? primaryVideoSource?.src ?? undefined);

  $effect(() => {
    lastIndex = index;
    onIndexChange?.(index);
  });

  $effect(() => {
    if (hideControls) return;
    const el = stripThumbEls[index];
    if (!el?.scrollIntoView) return;
    if (el.parentElement?.contains(document.activeElement)) el.focus({ preventScroll: true });
    el.scrollIntoView({ inline: "center", block: "nearest", behavior: "auto" });
  });

  $effect(() => {
    if (!current) return;
    if (activeEntityId !== current.id) {
      cancelGesture();
      activeEntityId = current.id;
      imageSourceIndex = 0;
      imageSourcesExhausted = false;
    }
    if (activeMediaKey === currentMediaKey) return;
    activeMediaKey = currentMediaKey;

    const warmed = !isCurrentVideo && currentImageSource
      ? untrack(() => warmedImages[currentImageSource.src])
      : undefined;
    ready = isCurrentVideo || Boolean(warmed);
    naturalW = positiveNumberValue(currentTechnical?.width) ?? warmed?.width ?? 0;
    naturalH = positiveNumberValue(currentTechnical?.height) ?? warmed?.height ?? 0;
    translateX = 0;
    translateY = 0;
    scale = 1;
    fitScale = 1;
    videoMuted = true;
    videoReady = false;
    videoIntrinsicW = 0;
    videoIntrinsicH = 0;
    videoPlayerHandle = undefined;
    nativeVideoEl = undefined;
    if (warmed) {
      scheduleFitForCurrentMedia(currentMediaKey);
    }
  });

  $effect(() => {
    if (!browser) return;
    for (const src of preloadImageSources) {
      warmImage(src);
    }
  });

  $effect(() => {
    if (!current || isCurrentVideo || ready || !currentImageSource) return;
    const warmed = warmedImages[currentImageSource.src];
    if (!warmed) return;
    naturalW = naturalW || positiveNumberValue(currentTechnical?.width) || warmed.width;
    naturalH = naturalH || positiveNumberValue(currentTechnical?.height) || warmed.height;
    scheduleFitForCurrentMedia(currentMediaKey);
  });

  function goPrev() {
    step(-1);
  }

  function goNext() {
    step(1);
  }

  function step(offset: number) {
    if (entities.length === 0) return;
    const next = index + offset;
    if (!loop && (next < 0 || next >= entities.length)) return;
    currentId = entities[(next + entities.length) % entities.length].id;
  }

  function resetTransform() {
    scale = fitScale || 1;
    translateX = 0;
    translateY = 0;
  }

  function clampTranslate() {
    if (!stageEl || !naturalW || !naturalH) return;
    const rect = stageEl.getBoundingClientRect();
    const dispW = naturalW * scale;
    const dispH = naturalH * scale;
    const maxX = Math.max(0, (dispW - rect.width) / 2);
    const maxY = Math.max(0, (dispH - rect.height) / 2);
    const marginX = Math.max(40, rect.width * 0.1);
    const marginY = Math.max(40, rect.height * 0.1);
    translateX = Math.min(maxX + marginX, Math.max(-(maxX + marginX), translateX));
    translateY = Math.min(maxY + marginY, Math.max(-(maxY + marginY), translateY));
  }

  function applyFit(keepZoom = false) {
    if (!stageEl || !naturalW || !naturalH) return;
    const rect = stageEl.getBoundingClientRect();
    const next = Math.min((rect.width * 0.98) / naturalW, (rect.height * 0.98) / naturalH, MAX_SCALE);
    if (!next) return;
    const relativeZoom = keepZoom ? scale / fitScale : 1;
    fitScale = next;
    if (relativeZoom === 1) {
      resetTransform();
    } else {
      const old = scale;
      scale = Math.min(MAX_SCALE, fitScale * relativeZoom);
      translateX *= scale / old;
      translateY *= scale / old;
      clampTranslate();
    }
    ready = true;
  }

  function scheduleFitForCurrentMedia(mediaKey: string | null) {
    if (!mediaKey) return;
    queueMicrotask(() => {
      if (activeMediaKey !== mediaKey) return;
      applyFit();
    });
  }

  function rememberWarmedImage(src: string | null | undefined, width: number, height: number) {
    if (!src) return;
    const next = {
      width: width > 0 ? width : 1,
      height: height > 0 ? height : 1,
    };
    const currentDimensions = warmedImages[src];
    if (currentDimensions?.width === next.width && currentDimensions.height === next.height) return;
    warmedImages = { ...warmedImages, [src]: next };
  }

  function warmImage(src: string | null | undefined) {
    if (!browser || !src) return;
    if (untrack(() => warmedImages[src]) || pendingImageWarmers.has(src)) return;

    const img = new Image();
    pendingImageWarmers.set(src, img);
    img.decoding = "async";
    img.onload = () => {
      pendingImageWarmers.delete(src);
      rememberWarmedImage(src, img.naturalWidth, img.naturalHeight);
    };
    img.onerror = () => {
      pendingImageWarmers.delete(src);
    };
    img.src = src;
    if (img.complete && img.naturalWidth > 0) {
      img.onload?.(new Event("load"));
    }
  }

  function handleImageLoad(event: Event) {
    const el = event.currentTarget as HTMLImageElement;
    naturalW = el.naturalWidth || naturalW || 1;
    naturalH = el.naturalHeight || naturalH || 1;
    rememberWarmedImage(el.getAttribute("src") ?? currentImageSource?.src, naturalW, naturalH);
    applyFit();
  }

  function handleImageError() {
    if (imageSourceIndex + 1 < currentImageSources.length) {
      imageSourceIndex += 1;
      return;
    }

    imageSourcesExhausted = true;
    ready = true;
  }

  function rememberVideoDimensions(video: HTMLVideoElement | null | undefined) {
    videoIntrinsicW = video?.videoWidth || videoIntrinsicW;
    videoIntrinsicH = video?.videoHeight || videoIntrinsicH;
  }

  function handleVideoCanPlay() {
    rememberVideoDimensions(stageEl?.querySelector("video"));
    videoReady = true;
  }

  async function handleNativeVideoCanPlay(event: Event) {
    const video = event.currentTarget as HTMLVideoElement;
    rememberVideoDimensions(video);
    videoReady = true;
    if (!video.paused) return;
    try {
      await video.play();
    } catch {
      // Muted autoplay is requested declaratively as well; native controls remain available
      // if a browser policy still requires an explicit user gesture.
    }
  }

  function handleNativeVolumeChange(event: Event) {
    videoMuted = (event.currentTarget as HTMLVideoElement).muted;
  }

  function zoomBy(delta: number, centerX?: number, centerY?: number) {
    if (isCurrentVideo || infoOpen) return;
    const old = scale;
    let next = old * (1 + delta);
    next = Math.min(MAX_SCALE, Math.max(MIN_SCALE * fitScale, next));
    if (next === old) return;
    if (centerX != null && centerY != null && stageEl) {
      const rect = stageEl.getBoundingClientRect();
      const cx = centerX - rect.left - rect.width / 2;
      const cy = centerY - rect.top - rect.height / 2;
      translateX = cx - ((cx - translateX) * next) / old;
      translateY = cy - ((cy - translateY) * next) / old;
    }
    scale = next;
    clampTranslate();
  }

  function handleWheel(event: WheelEvent) {
    if (isCurrentVideo) return;
    cancelTap();
    event.preventDefault();
    zoomBy(event.deltaY < 0 ? 0.12 : -0.12, event.clientX, event.clientY);
  }

  function handlePointerDown(event: PointerEvent) {
    suppressStageClick = false;
    if (isCurrentVideo) {
      // Track touch gestures so a horizontal swipe navigates (or a downward
      // swipe dismisses) even over a video. Mouse and the timeline scrubber
      // (which stops propagation) keep their normal behaviour: a plain tap
      // still toggles play because we never capture the pointer here.
      pointerStart =
        event.pointerType === "mouse" ? null : { x: event.clientX, y: event.clientY, t: Date.now() };
      panning = false;
      return;
    }
    if (event.pointerType === "mouse" && event.button !== 0) return;
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    if (event.pointerType === "touch") {
      touches.set(event.pointerId, event);
      if (touches.size > 1) {
        // Neither finger lifting from a pinch should trigger a swipe or toggle controls.
        pointerStart = null;
        panning = false;
        cancelTap();
        return;
      }
    }
    pointerStart = { x: event.clientX, y: event.clientY, t: Date.now() };
    panning = scale > fitScale + 0.02;
  }

  function handlePointerMove(event: PointerEvent) {
    const previous = touches.get(event.pointerId);
    if (previous) {
      touches.set(event.pointerId, event);
      if (touches.size === 2) {
        const [first, second] = touches.values();
        const anchor = first === event ? second : first;
        const before = Math.hypot(previous.clientX - anchor.clientX, previous.clientY - anchor.clientY);
        const after = Math.hypot(event.clientX - anchor.clientX, event.clientY - anchor.clientY);
        if (before > 0) zoomBy(after / before - 1, anchor.clientX, anchor.clientY);
        return;
      }
    }
    if (!pointerStart || !panning) return;
    translateX += event.movementX;
    translateY += event.movementY;
    clampTranslate();
  }

  function handlePointerUp(event: PointerEvent) {
    const wasPinching = touches.size === 2;
    if (touches.delete(event.pointerId) && wasPinching && scale <= fitScale + 0.02) resetTransform();
    if (isCurrentVideo) {
      const start = pointerStart;
      pointerStart = null;
      panning = false;
      if (!start) return;

      const dx = event.clientX - start.x;
      const dy = event.clientY - start.y;
      const elapsed = Date.now() - start.t;
      const absX = Math.abs(dx);
      const absY = Math.abs(dy);
      if (elapsed < 700 && Math.max(absX, absY) > 60) {
        if (absX > absY * 1.3) {
          if (dx < 0) goNext();
          else goPrev();
          // Swallow the trailing click so it doesn't toggle play on the
          // outgoing video.
          suppressStageClick = true;
          return;
        }
        if (absY > absX * 1.3 && dy > 0) {
          onClose();
          suppressStageClick = true;
          return;
        }
      }
      return;
    }

    const start = pointerStart;
    pointerStart = null;
    if (!start) return;

    const dx = event.clientX - start.x;
    const dy = event.clientY - start.y;
    const elapsed = Date.now() - start.t;
    const absX = Math.abs(dx);
    const absY = Math.abs(dy);
    const moved = Math.hypot(dx, dy) > 6;
    const wasPanning = panning;
    panning = false;
    if (wasPanning && moved) return;

    if (scale <= fitScale + 0.02 && event.pointerType !== "mouse") {
      if (elapsed < 700 && Math.max(absX, absY) > 60) {
        if (absX > absY * 1.3) {
          if (dx < 0) goNext();
          else goPrev();
          return;
        }
        if (absY > absX * 1.3 && dy > 0) {
          onClose();
          return;
        }
      }
    }

    // Reserve the second tap for zoom without flashing the chrome in between.
    if (!moved && elapsed < 700) {
      if (pendingTap !== undefined) {
        cancelTap();
        if (scale > fitScale + 0.02) resetTransform();
        else zoomBy(1.5, event.clientX, event.clientY);
      } else {
        pendingTap = setTimeout(toggleControls, DOUBLE_TAP_MS);
      }
    }
  }

  function cancelGesture() {
    touches.clear();
    pointerStart = null;
    panning = false;
    cancelTap();
  }

  function cancelTap() {
    clearTimeout(pendingTap);
    pendingTap = undefined;
  }

  function toggleControls() {
    cancelTap();
    if (infoOpen || isCurrentVideo || filters.open) return;
    // Keep focus inside the dialog while the focused toolbar is removed.
    navigationRoot?.focus({ preventScroll: true });
    immersive = !immersive;
  }

  function toggleInfo() {
    cancelGesture();
    if (!canOpenDetails) return;
    immersive = false;
    infoOpen = !infoOpen;
  }

  function handleStageClickCapture(event: MouseEvent) {
    if (!suppressStageClick) return;
    suppressStageClick = false;
    event.preventDefault();
    event.stopPropagation();
  }

  function setRating(value: number | null) {
    if (!current || !showRatingControls) return;
    ratingOverrides = { ...ratingOverrides, [current.id]: value };
    onRatingChange?.(current.id, value);
  }

  function handleRate(value: number) {
    setRating(currentRating === value ? null : value);
  }

  function toggleVideoMute() {
    if (nativeVideoEl) {
      nativeVideoEl.muted = !nativeVideoEl.muted;
      videoMuted = nativeVideoEl.muted;
      return;
    }
    videoPlayerHandle?.toggleMute();
    videoMuted = !videoMuted;
  }

  // Opening details removes the stage. Observe its replacement when returning to the image.
  $effect(() => {
    if (!stageEl) return;
    const observer = new ResizeObserver(() => applyFit(true));
    observer.observe(stageEl);
    return () => observer.disconnect();
  });

  onMount(() => {
    const onKey = createNavigationKeyHandler({
      scope: () => navigationRoot,
      prev: goPrev,
      next: goNext,
      extraKeys: {
        "+": () => zoomBy(0.25),
        "=": () => zoomBy(0.25),
        "-": () => zoomBy(-0.2),
        "_": () => zoomBy(-0.2),
        "0": () => resetTransform(),
        "i": toggleInfo,
        "I": toggleInfo,
        "f": toggleControls,
        "F": toggleControls,
        ...(showRatingControls
          ? {
              "1": () => handleRate(1),
              "2": () => handleRate(2),
              "3": () => handleRate(3),
              "4": () => handleRate(4),
              "5": () => handleRate(5),
            }
          : {}),
      },
    });

    const handleViewerKey = (event: KeyboardEvent) => {
      if (!filters.open) onKey(event);
    };
    // Escape dismisses the inspector before the surrounding fullscreen dialog.
    const closeInspector = (event: KeyboardEvent) => {
      if (!filters.open || event.key !== "Escape" || event.defaultPrevented) return;
      if (event.target instanceof Element && event.target.closest("[data-popover-content]")) return;
      event.stopPropagation();
      event.preventDefault();
      filters.setOpen(false);
    };
    window.addEventListener("keydown", closeInspector, true);
    window.addEventListener("keydown", handleViewerKey);
    return () => {
      window.removeEventListener("keydown", closeInspector, true);
      window.removeEventListener("keydown", handleViewerKey);
      cancelTap();
    };
  });

</script>

<svelte:head>
  {#each preloadSources as source (`${source.rel}:${source.as}:${source.src}`)}
    <link data-lightbox-preload rel={source.rel} as={source.as} href={source.src} />
  {/each}
</svelte:head>

<Dialog open fullscreen dismissible={!filters.open} ariaLabel={current?.title ?? "Media viewer"} {onClose}>
<div bind:this={navigationRoot} tabindex="-1" class="universal-lightbox outline-none">
  <PictureFilter settings={filters.settings} bind:filter={pictureFilter} />
  {#if hideControls}
    <Button variant="secondary" size="detail-icon" class="absolute right-3 top-3 z-20 pointer-events-none opacity-0 focus-visible:pointer-events-auto focus-visible:opacity-100"
      aria-label="Show controls" title="Show controls (F)" onclick={toggleControls}>
      <Minimize />
    </Button>
  {:else}
    <UniversalLightboxChrome
      {filters}
      title={current?.title}
      {counterText}
      {showRatingControls}
      {currentRating}
      {canOpenDetails}
      {infoOpen}
      hasVideoPlayback={hasCurrentVideoPlayback}
      {videoMuted}
      {downloadHref}
      {onClose}
      onRate={setRating}
      onToggleInfo={toggleInfo}
      onToggleVideoMute={toggleVideoMute}
      zoomPercent={Math.round(scale * 100)}
      onZoomOut={() => zoomBy(-0.2)}
      onZoomIn={() => zoomBy(0.25)}
      onResetZoom={resetTransform}
      onHide={toggleControls}
    />
  {/if}

  {#if infoOpen && detailsContent && current}
    <div class="details-back-page">
      {@render detailsContent(current)}
    </div>
  {:else}
    <div class="stage-row">
      <!-- svelte-ignore a11y_no_static_element_interactions -->
      <div
        bind:this={stageEl}
        class="stage"
        onwheel={handleWheel}
        onpointerdown={handlePointerDown}
        onpointermove={handlePointerMove}
        onpointerup={handlePointerUp}
        onpointercancel={cancelGesture}
        onclickcapture={handleStageClickCapture}
        style:cursor={!isCurrentVideo && scale > fitScale + 0.02 ? (panning ? "grabbing" : "grab") : "default"}
      >
        {#if current}
          <div
            class="media-frame"
            data-lightbox-media
            style:transform={isCurrentVideo ? undefined : `translate(${translateX}px, ${translateY}px) scale(${scale})`}
            style:opacity={ready ? 1 : 0}
          >
            <NsfwBlur isNsfw={current.isNsfw === true} class="lightbox-media-guard">
              {#if usesNativeAnimatedVideo && currentVideoSources.length > 0}
                <div
                  class="lightbox-video-shell"
                  class:has-natural-ratio={Boolean(currentVideoFit)}
                  class:is-ready={videoReady}
                  style={`--lightbox-video-aspect-ratio: ${currentVideoFit?.aspectRatio ?? "16 / 9"}; --lightbox-video-width-ratio: ${currentVideoFit?.widthToHeightRatio ?? 1.7777777778};`}
                >
                  {#if fallbackPoster}
                    <img class="lightbox-video-poster" style:filter={pictureFilter} src={fallbackPoster} alt="" aria-hidden="true" />
                  {/if}
                  {#key currentMediaKey}
                    <video
                      bind:this={nativeVideoEl}
                      class="lightbox-native-video"
                      style:filter={pictureFilter}
                      controls
                      autoplay
                      loop
                      playsinline
                      muted={videoMuted}
                      poster={fallbackPoster}
                      onloadedmetadata={handleNativeVideoCanPlay}
                      oncanplay={handleNativeVideoCanPlay}
                      onvolumechange={handleNativeVolumeChange}
                    >
                      {#each currentVideoSources as source (`${source.quality}:${source.src}`)}
                        <source src={source.src} type={source.type ?? undefined} />
                      {/each}
                    </video>
                  {/key}
                </div>
              {:else if isCurrentVideo && primaryVideoSource}
                <div
                  class="lightbox-video-shell"
                  class:has-natural-ratio={Boolean(currentVideoFit)}
                  class:is-ready={videoReady}
                  style={`--lightbox-video-aspect-ratio: ${currentVideoFit?.aspectRatio ?? "16 / 9"}; --lightbox-video-width-ratio: ${currentVideoFit?.widthToHeightRatio ?? 1.7777777778};`}
                >
                  {#if fallbackPoster}
                    <img class="lightbox-video-poster" style:filter={pictureFilter} src={fallbackPoster} alt="" aria-hidden="true" />
                  {/if}
                  <VideoPlayer
                    {pictureFilter}
                    bind:handle={videoPlayerHandle}
                    directSrc={primaryVideoSource.src}
                    codec={primaryVideoCodec}
                    sourceWidth={positiveNumberValue(currentTechnical?.width)}
                    sourceHeight={positiveNumberValue(currentTechnical?.height)}
                    poster={fallbackPoster}
                    defaultPlaybackMode={PLAYBACK_MODE.direct}
                    showCastControls={false}
                    chrome="minimal"
                    enableKeyboardShortcuts={false}
                    initialMuted={videoMuted}
                    onCanPlay={handleVideoCanPlay}
                    autoPlay
                    autoRepeat
                  />
                </div>
              {:else if isCurrentVideo && fallbackPoster}
                <img
                  bind:this={imageEl}
                  src={fallbackPoster}
                  alt={current.title}
                  class="lightbox-image"
                  style:filter={pictureFilter}
                  referrerpolicy="no-referrer"
                  style:width={naturalW ? `${naturalW}px` : undefined}
                  style:height={naturalH ? `${naturalH}px` : undefined}
                  onload={handleImageLoad}
                  onerror={handleImageError}
                  draggable="false"
                />
              {:else if imageSourcesExhausted}
                <div class="unsupported">The original file and available previews could not be loaded</div>
              {:else if currentImageSource}
                <img
                  bind:this={imageEl}
                  src={currentImageSource.src}
                  alt={current.title}
                  class="lightbox-image"
                  style:filter={pictureFilter}
                  referrerpolicy="no-referrer"
                  style:width={naturalW ? `${naturalW}px` : undefined}
                  style:height={naturalH ? `${naturalH}px` : undefined}
                  onload={handleImageLoad}
                  onerror={handleImageError}
                  draggable="false"
                />
              {:else}
                <div class="unsupported">No displayable media source</div>
              {/if}
            </NsfwBlur>
          </div>
        {/if}

      </div>
      {#if filters.open}
        <div class="picture-dock">
          <PictureFilterMenu {filters} inspector itemLabel={isCurrentVideo ? "This video" : "This image"} />
        </div>
      {/if}
    </div>
  {/if}

  {#if !hideControls && entities.length > 1}
    <div class="filmstrip" role="group" aria-label="Browse images">
      <Button variant="ghost" size="detail-icon" onclick={goPrev} disabled={!loop && index === 0}
        aria-label="Previous" title="Previous (←)">
        <ChevronLeft />
      </Button>
      <div class="thumb-strip">
        {#each entities as item, i (item.id)}
          <Button variant="ghost" size="detail-icon"
            onclick={() => (currentId = item.id)}
            bind:ref={() => stripThumbEls[i] ?? null, next => stripThumbEls[i] = next ?? undefined}
            class={cn("thumbnail overflow-hidden p-0 opacity-60 hover:opacity-100", i === index && "opacity-100")}
            aria-label={`Image ${counterStart + i + 1}`}
            aria-current={i === index ? "true" : undefined}
            tabindex={i === index ? 0 : -1}
            title={item.title}
          >
            <NsfwBlur isNsfw={item.isNsfw === true} class="size-full">
              {@const thumbnail = getThumbnailUrl(item.capabilities) ?? item.coverUrl}
              {#if thumbnail}
                <img src={thumbnail} alt="" loading="lazy" class="size-full object-cover" />
              {:else}
                {counterStart + i + 1}
              {/if}
            </NsfwBlur>
          </Button>
        {/each}
      </div>
      <Button variant="ghost" size="detail-icon" onclick={goNext} disabled={!loop && index === entities.length - 1}
        aria-label="Next" title="Next (→)">
        <ChevronRight />
      </Button>
    </div>
  {/if}
</div>
</Dialog>

<style>
  .universal-lightbox {
    position: relative;
    display: flex;
    flex-direction: column;
    width: 100dvw;
    height: 100dvh;
    max-width: 100dvw;
    max-height: 100dvh;
    overflow: hidden;
    isolation: isolate;
    background: #000;
    color: var(--color-text-primary, #f2eed8);
  }

  .stage-row {
    display: flex;
    flex-direction: column;
    overflow: hidden;
    min-height: 0;
    flex: 1;
  }

  .picture-dock {
    contain: size;
    flex: 0 0 min(58%, 36rem);
    border-top: 1px solid var(--color-border-subtle);
  }

  @media (min-width: 44rem) {
    .stage-row { flex-direction: row; }
    .picture-dock {
      flex-basis: min(40%, 25rem);
      border-top: 0;
      border-inline-start: 1px solid var(--color-border-subtle);
    }
  }

  .details-back-page {
    min-height: 0;
    flex: 1;
    overflow-y: auto;
    background:
      radial-gradient(circle at top left, rgb(199 201 204 / 0.1), transparent 34rem),
      var(--color-bg, #050508);
  }

  .details-back-page :global(.entity-detail) {
    min-height: 100%;
  }

  .stage {
    position: relative;
    min-height: 0;
    min-width: 0;
    flex: 1;
    overflow: hidden;
    user-select: none;
    /* Deliver all touch gestures to our pointer handlers; without this the
       browser claims horizontal swipes for back-navigation and fires
       pointercancel mid-swipe, so swipe-to-navigate/dismiss never registers. */
    touch-action: none;
  }

  .media-frame {
    position: absolute;
    inset: 0;
    display: flex;
    align-items: center;
    justify-content: center;
    transform-origin: center center;
  }

  .media-frame :global(.lightbox-media-guard) {
    display: flex;
    align-items: center;
    justify-content: center;
    width: 100%;
    height: 100%;
  }

  .media-frame :global(.prismedia-player-surface) {
    border: 0;
    background: transparent;
  }

  .media-frame :global([data-testid="vidstack-video-player"]) {
    aspect-ratio: inherit;
    display: flex;
    align-items: center;
    justify-content: center;
    width: 100%;
    height: auto;
    max-width: 100%;
    max-height: 100%;
  }

  .media-frame :global([data-testid="vidstack-video-player"] .prismedia-player-surface) {
    width: 100%;
    height: auto;
    max-height: 100%;
    aspect-ratio: inherit;
  }

  .media-frame :global(.prismedia-media-engine) {
    width: 100%;
    height: auto;
    max-width: 100%;
    max-height: 100%;
    aspect-ratio: inherit;
  }

  .lightbox-video-shell {
    --lightbox-video-aspect-ratio: 16 / 9;
    --lightbox-video-max-height: calc((100dvh - 10rem) * 0.98);
    --lightbox-video-width-ratio: 1.7777777778;
    position: relative;
    display: flex;
    width: min(98dvw, 100%, calc(var(--lightbox-video-max-height) * var(--lightbox-video-width-ratio)));
    max-width: min(98dvw, 100%);
    height: auto;
    max-height: min(98%, var(--lightbox-video-max-height));
    aspect-ratio: var(--lightbox-video-aspect-ratio);
    align-items: center;
    justify-content: center;
    background: #000;
  }

  .lightbox-video-shell.has-natural-ratio {
    width: min(98dvw, 100%, calc(var(--lightbox-video-max-height) * var(--lightbox-video-width-ratio)));
  }

  .lightbox-video-poster {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    object-fit: contain;
    opacity: 1;
    transition: opacity 160ms ease;
  }

  .lightbox-video-shell :global([data-testid="vidstack-video-player"]) {
    width: 100%;
    max-width: 100%;
    height: auto;
    opacity: 0;
    transition: opacity 160ms ease;
  }

  .lightbox-native-video {
    width: 100%;
    max-width: 100%;
    height: 100%;
    max-height: 100%;
    object-fit: contain;
    opacity: 0;
    transition: opacity 160ms ease;
  }

  .lightbox-video-shell.is-ready .lightbox-native-video {
    opacity: 1;
  }

  .lightbox-video-shell.is-ready :global([data-testid="vidstack-video-player"]) {
    opacity: 1;
  }

  .lightbox-video-shell.is-ready .lightbox-video-poster {
    opacity: 0;
  }

  .lightbox-image {
    max-width: none;
    pointer-events: none;
  }

  .unsupported {
    border: 1px solid var(--color-border, #1c2235);
    background: var(--color-surface-2, #101420);
    padding: 1rem 1.25rem;
    color: var(--color-text-muted, #8a93a6);
    font-size: 0.85rem;
  }

  .filmstrip {
    display: flex;
    align-items: center;
    justify-content: center;
    gap: var(--spacing-control-gap-sm);
    padding: var(--spacing-control-gap-sm) var(--spacing-control-gap) calc(var(--spacing-control-gap-sm) + env(safe-area-inset-bottom, 0px));
    border-top: 1px solid var(--color-border-subtle);
    background: var(--color-surface-1);
  }

  .thumb-strip {
    display: flex;
    min-width: 0;
    gap: var(--spacing-control-gap);
    padding: var(--spacing-control-gap-sm);
    overflow-x: auto;
    scrollbar-width: thin;
    overscroll-behavior-x: contain;
    scroll-behavior: smooth;
  }

  .thumb-strip :global(.thumbnail[aria-current]) {
    outline: 2px solid var(--color-text-primary);
    outline-offset: 2px;
  }

  @media (prefers-reduced-motion: reduce) {
    .thumb-strip { scroll-behavior: auto; }
  }
</style>
