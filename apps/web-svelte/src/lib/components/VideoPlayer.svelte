<script module lang="ts">
  export type {
    ActiveCue,
    VideoPlayerAudioTrack,
    VideoPlayerHandle,
    VideoPlayerMarker,
  } from "./video-player-types";
</script>

<script lang="ts">
  import "vidstack/player";
  import "vidstack/player/ui";
  import Hls from "hls.js";

  import { onMount, untrack } from "svelte";
  import {
    Cast,
    Loader,
    Maximize,
    Minimize,
    RotateCwSquare,
    ListVideo,
    Play,
    PanelRightOpen,
    Volume2,
    VolumeX,
  } from "@lucide/svelte";
  import {
    Button,
    Popover,
    buttonVariants,
    Slider,
    cn,
    findFrameAtTime,
    loadTrickplayFrames,
    type TrickplayFrame,
  } from "@prismedia/ui-svelte";
  import {
    isHLSProvider,
    type AudioTrack,
    type MediaCanPlayEvent,
    type MediaErrorEvent,
    type MediaProviderChangeEvent,
    type MediaTimeUpdateEvent,
    TextTrack,
    type VTTCueInit,
    type VideoQuality,
  } from "vidstack";
  import type { MediaPlayerElement } from "vidstack/elements";
  import {
    type SubtitleAppearance, type SubtitleCue,
    type SubtitlePreferenceTerm,
    type VideoSubtitleTrack,
  } from "$lib/player/subtitle-types";
  import { fetchVideoSubtitleCues } from "$lib/player/video-subtitles";
  import { createVideoKeyboardHandler } from "$lib/player/video-keyboard";
  import { VIDEO_PLAYBACK_METHOD, type PlaybackModeCode } from "$lib/api/generated/codes";
  import {
    enterMediaFullscreen,
    exitDocumentFullscreen,
    isDocumentFullscreen,
  } from "$lib/fullscreen";
  import { buildMediaArtwork } from "$lib/media-session";
  import {
    abortVideoElementLoad,
    adaptiveHlsBufferConfig,
    canUseDirectPlayback,
    fallbackPlaybackModeForError,
    hlsStatusUrlForSrc,
    normalizeInitialPlaybackTime,
    resolveEffectivePlaybackMethod,
    resolveMediaLoadStrategy,
  } from "$lib/player/video-player-load";
  import { playbackMethodBadge, resolutionBadge, type StreamMethod } from "$lib/player/media-badges";
  import {
    readQualityPreference,
    writeQualityPreference,
  } from "$lib/player/quality-preference";
  import { resolveInitialVideoPlayerSourcePolicy } from "$lib/player/video-player-source-policy";
  import { isFatalVideoDecodeError } from "$lib/player/video-player-errors";
  import { shouldPreferNativeHLS } from "$lib/player/native-hls";
  import {
    pickPreferredSubtitleTrack,
    readLocalSubtitleAppearance,
    resolveSubtitleAppearance,
    writeLocalSubtitleAppearance,
  } from "$lib/player/subtitle-appearance";
  import {
    buildTimelineChapterCues,
    findTimelineChapterTitle,
  } from "$lib/player/timeline-chapters";
  import {
    formatTime,
    formatBandwidth,
    formatDimensions,
    qualityLabel,
    audioTrackLabel,
    languageLabel,
  } from "./video-player-format";
  import {
    GOOGLE_CAST_SENDER_URL,
    HLS_RETRY_AFTER_SECONDS,
    MARKER_CHAPTERS_TRACK_ID,
    type ActiveCue,
    type AudioTrackOption,
    type CastWindow,
    type HlsStatus,
    type PlaybackMode,
    type PlayerQualityRung,
    type QualityMode,
    type QualityOption,
    type SettingsView,
    type VideoPlayerAudioTrack,
    type VideoPlayerHandle,
    type VideoPlayerMarker,
  } from "./video-player-types";
  import PictureFilter from "./PictureFilter.svelte";
  import PictureFilterMenu from "./PictureFilterMenu.svelte";
  import { PictureFilters } from "./picture-filters.svelte";
  import FilmStrip from "./FilmStrip.svelte";
  import VideoSettingsMenu from "./VideoSettingsMenu.svelte";
  import VideoStatusBar from "./VideoStatusBar.svelte";
  import VideoSubtitleOverlay from "./VideoSubtitleOverlay.svelte";
  import VideoTimeline from "./VideoTimeline.svelte";
  import VideoTransportControls from "./VideoTransportControls.svelte";

  interface Props {
    /** Playing entity that owns the in-player editor, including any inherited settings. */
    filterEntityId?: string;
    hideNsfw?: boolean;
    /** External preview from a parent editor or lightbox, with no in-player editing. */
    pictureFilter?: string;
    src?: string;
    directSrc?: string;
    codec?: string | null;
    sourceWidth?: number | null;
    sourceHeight?: number | null;
    colorPipelineLabel?: string | null;
    /** Marketing resolution tier of the source ("4K", "1080p", …) for the status badge. */
    resolutionLabel?: string | null;
    /** Friendly HDR format of the source ("Dolby Vision", "HDR10", …), or null for SDR. */
    dynamicRangeLabel?: string | null;
    /** Source video codec as viewers know it ("HEVC", "H.264", …). */
    videoCodecLabel?: string | null;
    /** Default audio track's format descriptor ("Dolby Atmos 7.1", …) for the status badge. */
    audioFormatLabel?: string | null;
    /** The server's negotiated delivery method, before any client-side fallback. */
    streamMethod?: StreamMethod;
    /** Manual quality tiers the viewer can pin, each a ready-to-load variant URL. */
    qualityRungs?: PlayerQualityRung[];
    poster?: string;
    /** Title of the playing media, published to the OS media controls via the Media Session API. */
    mediaTitle?: string;
    /** Series, show, or studio shown as the "artist" on the OS media controls. */
    mediaArtist?: string;
    markers?: VideoPlayerMarker[];
    duration?: number;
    onMarkerClick?: (marker: VideoPlayerMarker) => void;
    onCanPlay?: () => void;
    onPlayStarted?: () => void;
    /** Fires whenever playback enters the playing state, including resume after pause. */
    onPlaybackActive?: () => void;
    /** Fires whenever playback leaves the playing state without implying completion. */
    onPlaybackPaused?: () => void;
    onTimeUpdate?: (time: number) => void;
    trickplayPlaylist?: string;
    initialTime?: number;
    subtitleTracks?: VideoSubtitleTrack[];
    audioTrackOptions?: VideoPlayerAudioTrack[];
    onAudioTrackChange?: (streamIndex: number) => void | Promise<void>;
    activeSubtitleTrackId?: string | null;
    onActiveSubtitleTrackIdChange?: (id: string | null) => void;
    onActiveCueChange?: (cue: ActiveCue | null) => void;
    subtitleChoiceLocked?: boolean;
    subtitleDefaults?: {
      autoEnable: boolean;
      preferredTerms: SubtitlePreferenceTerm[];
      appearance: SubtitleAppearance;
    };
    isTranscriptSidecarOpen?: boolean;
    onTranscriptSidecarToggle?: () => void;
    defaultPlaybackMode?: PlaybackModeCode;
    /**
     * Last-resort recovery for a fatal decode/MSE error. Invoked after direct↔HLS
     * fallback is exhausted (e.g. the server remuxed a stream the browser cannot
     * actually decode). Should request a new plan with direct play and stream-copy
     * disabled and return a guaranteed-playable transcode URL, or null if no compatible
     * stream is available. Anything that fails to decode escalates to H.264.
     */
    onForceTranscode?: (atSeconds: number) => Promise<string | null>;
    /** Keep the timeline and transport visible while editing beside the player. */
    pinControls?: boolean;
    showCastControls?: boolean;
    chrome?: "full" | "minimal";
    enableKeyboardShortcuts?: boolean;
    initialMuted?: boolean;
    onEnded?: () => void;
    autoPlay?: boolean;
    autoRepeat?: boolean;
    handle?: VideoPlayerHandle;
  }

  let {
    filterEntityId,
    hideNsfw = true,
    pictureFilter,
    src,
    directSrc,
    codec,
    sourceWidth = null,
    sourceHeight = null,
    colorPipelineLabel = null,
    resolutionLabel = null,
    dynamicRangeLabel = null,
    videoCodecLabel = null,
    audioFormatLabel = null,
    streamMethod = VIDEO_PLAYBACK_METHOD.transcode,
    qualityRungs = [],
    poster,
    mediaTitle,
    mediaArtist,
    markers = [],
    duration: propDuration,
    onMarkerClick,
    onCanPlay,
    onPlayStarted,
    onPlaybackActive,
    onPlaybackPaused,
    onTimeUpdate,
    trickplayPlaylist,
    initialTime = 0,
    subtitleTracks = [],
    audioTrackOptions = [],
    onAudioTrackChange,
    activeSubtitleTrackId: controlledSubtitleId,
    onActiveSubtitleTrackIdChange,
    onActiveCueChange,
    subtitleChoiceLocked = false,
    subtitleDefaults,
    isTranscriptSidecarOpen = false,
    onTranscriptSidecarToggle,
    defaultPlaybackMode,
    onForceTranscode,
    pinControls = false,
    showCastControls = true,
    chrome = "full",
    enableKeyboardShortcuts = true,
    initialMuted = false,
    onEnded,
    autoPlay: requestAutoPlay = false,
    autoRepeat = false,
    handle = $bindable(),
  }: Props = $props();

  const filters = new PictureFilters(() => filterEntityId, () => hideNsfw);
  let localFilter = $state("");
  const pinned = $derived(pinControls || filters.open);

  let containerEl: HTMLDivElement | undefined = $state();
  let player: MediaPlayerElement | undefined = $state();
  let videoEl: HTMLVideoElement | null = $state(null);

  // Feed VidStack an absolute artwork URL for the OS Media Session. VidStack otherwise falls back to
  // the (root-relative) poster, which the OS Now-Playing handler cannot resolve, so the thumbnail
  // never appears on the lock screen / media controls.
  $effect(() => {
    if (!player) return;
    player.artwork = buildMediaArtwork(poster);
  });
  let directCapabilityProbe: HTMLVideoElement | null = $state(null);
  let mediaMounted = $state(false);
  let controlsTimeout: number | null = null;
  let initialMutedSyncTimer: number | null = null;
  let playTracked = false;
  let endedTracked = false;
  let lastSourceKey = "";
  let muteTouched = false;
  let lastNonZeroVolume = 1;
  let pendingSeekTime: number | null = null;
  let pendingAutoPlay = $state(false);
  let autoPlayBlocked = $state(false);
  const autoPlay = $derived(requestAutoPlay && !autoPlayBlocked);
  let markerChaptersTrack: TextTrack | null = null;
  let hlsReadySrc: string | undefined = $state();
  let failedDirectSrc = $state<string | null>(null);
  // Last-resort transcode URL obtained via onForceTranscode after direct↔HLS fallback fails.
  // When set it overrides the HLS source; reset whenever a genuinely new source loads.
  let forcedTranscodeSrc = $state<string | null>(null);
  let forceTranscodeRequested = false;
  // A single play() retry guard. A play() rejection on first attempt is usually transient (the
  // source is still spinning up, or the request was interrupted by a load); we retry once rather
  // than treating it as a fatal error. Reset on each new source.
  let playRetried = false;
  const preferNativeHLS = shouldPreferNativeHLS(typeof navigator === "undefined" ? null : navigator);

  let playbackMode = $state<PlaybackMode>("hls");
  let qualityMode = $state<QualityMode>("auto");
  // The name of the manually-pinned quality tier, or null for server-chosen ("Auto").
  let selectedRungName = $state<string | null>(null);
  // svelte-ignore state_referenced_locally
  let currentTime = $state(normalizeInitialPlaybackTime(initialTime, propDuration ?? 0));
  let duration = $state(0);
  let playing = $state(false);
  let buffering = $state(false);
  // svelte-ignore state_referenced_locally
  let muted = $state(initialMuted);
  let volume = $state(1);
  let playbackRate = $state(1);
  let showControls = $state(true);
  let bufferAhead = $state(0);
  let activeQualityLabel = $state<string | null>(null);
  let activeQualityDimensionsLabel = $state<string | null>(null);
  let activeQualityResolutionLabel = $state<string | null>(null);
  let audioTracks = $state<AudioTrackOption[]>([]);
  let selectedAudioTrackLabel = $state<string | null>(null);
  let playerNotice = $state<string | null>(null);
  let timelineHover = $state<{
    chapterTitle: string | null;
    markerTitles: string[];
    percent: number;
    time: number;
  } | null>(null);
  let timelineTrickplayFrames = $state<TrickplayFrame[] | null>(null);
  let timelineTrickplayError = $state(false);
  let fullscreen = $state(false);
  let fullscreenButton: HTMLButtonElement | null = $state(null);
  let rotation = $state(0);
  let markersOpen = $state(false);
  const orderedMarkers = $derived([...markers].sort((a, b) => a.time - b.time));
  let settingsMenuRendered = $state(false);
  let settingsView = $state<SettingsView>("root");
  let internalSubtitleId = $state<string | null>(null);
  let activeTrackCues = $state<SubtitleCue[]>([]);
  let activeCueText = $state<string | null>(null);
  let localAppearance = $state<Partial<SubtitleAppearance> | null>(null);
  let autoSelected = false;
  let autoSelectionKey = "";
  let googleCastFrameworkPromise: Promise<boolean> | null = null;
  let googleCastFrameworkAvailable = false;

  const directPlayable = $derived.by(() => {
    const video = (videoEl ?? directCapabilityProbe) as HTMLVideoElement | null;
    return canUseDirectPlayback({
      directSrc,
      codec,
      canPlayType: video ? video.canPlayType.bind(video) : undefined,
    });
  });
  const requiresServerAudioSelection = $derived(audioTrackOptions.length > 1);
  const directAvailable = $derived(Boolean(
    directSrc && directPlayable && failedDirectSrc !== directSrc && !requiresServerAudioSelection,
  ));
  const effectiveMode = $derived<PlaybackMode>(
    playbackMode === "direct" && directAvailable ? "direct" : "hls",
  );
  // The active HLS URL: a forced-transcode URL (recovery) takes precedence over the negotiated src.
  // A manually-pinned quality tier streams its own variant playlist; otherwise the server-chosen src.
  const selectedRungUrl = $derived(
    qualityRungs.find((rung) => rung.name === selectedRungName)?.url ?? null,
  );
  const effectiveHlsSrc = $derived(forcedTranscodeSrc ?? selectedRungUrl ?? src);
  const requestedPlayerSrc = $derived(effectiveMode === "direct" ? directSrc : effectiveHlsSrc);
  const playerSrc = $derived(requestedPlayerSrc === hlsReadySrc ? requestedPlayerSrc : undefined);
  const mediaLoadStrategy = $derived(
    resolveMediaLoadStrategy({ effectiveMode, hasPlayIntent: autoPlay || pendingAutoPlay || playing }),
  );
  const hasFilmStrip = $derived(Boolean(trickplayPlaylist && duration > 0));
  const markerChapterCues = $derived(buildTimelineChapterCues(markers, duration));
  const currentMarker = $derived.by(() => {
    const marker = orderedMarkers.findLast(item => item.time <= currentTime);
    return marker && (marker.endTime == null || currentTime < marker.endTime) ? marker : null;
  });
  const timelinePreviewFrame = $derived.by(() => {
    if (
      timelineTrickplayError ||
      !timelineHover ||
      !timelineTrickplayFrames ||
      timelineTrickplayFrames.length === 0
    ) {
      return null;
    }
    return timelineTrickplayFrames[findFrameAtTime(timelineTrickplayFrames, timelineHover.time)] ?? null;
  });
  const timelinePreviewSpriteDims = $derived.by(() => {
    if (!timelineTrickplayFrames) return { width: 0, height: 0 };
    return {
      width: timelineTrickplayFrames.reduce((max, frame) => Math.max(max, frame.x + frame.width), 0),
      height: timelineTrickplayFrames.reduce((max, frame) => Math.max(max, frame.y + frame.height), 0),
    };
  });
  const activeSubtitleId = $derived(
    controlledSubtitleId !== undefined ? controlledSubtitleId : internalSubtitleId,
  );
  const appearance = $derived(
    resolveSubtitleAppearance(subtitleDefaults?.appearance ?? null, localAppearance),
  );
  // Quality menu: Direct (when the original plays as-is) + Auto + each manual tier, highest first.
  const qualityOptions = $derived<QualityOption[]>([
    ...(directAvailable ? [{ value: "direct" as const, label: "Direct" }] : []),
    { value: "auto" as const, label: "Auto" },
    ...qualityRungs.map((rung) => ({ value: rung.name, label: rung.label })),
  ]);
  const pinnedRungLabel = $derived(
    qualityRungs.find((rung) => rung.name === selectedRungName)?.label ?? null,
  );
  const selectedQualityLabel = $derived(
    effectiveMode === "direct"
      ? "Direct"
      : pinnedRungLabel ??
        `Auto${activeQualityResolutionLabel ? ` · ${activeQualityResolutionLabel}` : ""}`,
  );
  const sourceResolutionLabel = $derived(formatDimensions(sourceWidth, sourceHeight));
  // Landscape tiers can overstate the resolution of a portrait source.
  const resolutionBadgeLabel = $derived(
    sourceResolutionLabel && sourceWidth && sourceHeight && sourceWidth < sourceHeight
      ? sourceResolutionLabel.replace("x", "×")
      : resolutionLabel ?? resolutionBadge(sourceWidth, sourceHeight),
  );
  // Report what the selected player source is actually doing. A direct negotiation that the client
  // routes through an adaptive rendition is transcoding; only a negotiated remux is Direct Stream.
  const playbackMethod = $derived<StreamMethod>(
    resolveEffectivePlaybackMethod({
      effectiveMode,
      negotiatedMethod: streamMethod,
      forcedTranscode: Boolean(forcedTranscodeSrc),
    }),
  );
  const playbackMethodLabel = $derived(playbackMethodBadge(playbackMethod).label);
  const playbackMethodHint = $derived(playbackMethodBadge(playbackMethod).hint);
  // When transcoding, show the output the viewer is getting (quality, and SDR when tone-mapped).
  const playbackMethodDetail = $derived.by(() => {
    if (playbackMethod !== VIDEO_PLAYBACK_METHOD.transcode) return null;
    // The server always transcodes to H.264, tone-mapping HDR down to SDR; show that real output.
    const parts: string[] = [];
    if (activeQualityResolutionLabel) parts.push(activeQualityResolutionLabel);
    parts.push("H.264");
    if (dynamicRangeLabel) parts.push("SDR");
    return parts.join(" · ");
  });
  // The audio format of the track the viewer is hearing, tracking selection when there are several.
  const activeAudioFormatLabel = $derived(
    audioTrackOptions.find((track) => track.selected)?.formatLabel ?? audioFormatLabel,
  );
  // Tooltip detail for the video badge: exact pixels and source codec for anyone who wants it.
  const videoBadgeDetail = $derived(
    [sourceResolutionLabel, videoCodecLabel].filter(Boolean).join(" · ") || null,
  );
  const fullChrome = $derived(chrome === "full");
  const playbackProgressPercent = $derived(
    duration > 0 ? Math.max(0, Math.min(100, (currentTime / duration) * 100)) : 0,
  );
  const bufferedProgressPercent = $derived(
    duration > 0
      ? Math.max(
          playbackProgressPercent,
          Math.max(0, Math.min(100, ((currentTime + bufferAhead) / duration) * 100)),
        )
      : 0,
  );
  const displayedAudioTracks = $derived<AudioTrackOption[]>(
    audioTrackOptions.length > 1
      ? audioTrackOptions.map((track) => ({
          id: track.id,
          index: -1,
          streamIndex: track.streamIndex,
          label: track.label,
          selected: track.selected,
          source: "external" as const,
        }))
      : audioTracks.length > 0
        ? audioTracks
        : [
            {
              id: "default-audio",
              index: -1,
              streamIndex: null,
              label: "Default audio",
              selected: true,
              source: "external",
            },
          ],
  );
  const displayedAudioTrackLabel = $derived(
    selectedAudioTrackLabel ?? displayedAudioTracks.find((track) => track.selected)?.label ?? "Audio",
  );
  const activeSubtitleLabel = $derived.by(() => {
    if (!activeSubtitleId) return "Off";
    const track = subtitleTracks.find((candidate) => candidate.id === activeSubtitleId);
    if (!track) return "On";
    const lang = languageLabel(track.language);
    return track.label ? `${lang} - ${track.label}` : lang;
  });

  const assTrackForRender = $derived.by(() => {
    if (!activeSubtitleId) return null;
    const track = subtitleTracks.find((t) => t.id === activeSubtitleId);
    if (!track) return null;
    if (track.sourceFormat !== "ass" && track.sourceFormat !== "ssa") return null;
    if (!track.sourceUrl) return null;
    return track;
  });
  const showTextSubtitleCue = $derived(
    Boolean(activeCueText && !isAssTrackActive(activeSubtitleId, subtitleTracks)),
  );

  function isAssTrackActive(
    id: string | null | undefined,
    tracks: readonly VideoSubtitleTrack[],
  ): boolean {
    if (!id) return false;
    const track = tracks.find((x) => x.id === id);
    if (!track) return false;
    return (track.sourceFormat === "ass" || track.sourceFormat === "ssa") && !!track.sourceUrl;
  }

  function mediaElement() {
    const video = videoEl ?? player?.querySelector("video") ?? containerEl?.querySelector("video") ?? null;
    if (video && video !== videoEl) videoEl = video;
    return video;
  }

  function syncVideoElement() {
    const video = player?.querySelector("video") ?? containerEl?.querySelector("video") ?? null;
    if (video !== videoEl) videoEl = video;
    return video;
  }

  function closeMenus() {
    markersOpen = false;
    closeSettings();
  }

  function clearControlsTimer() {
    if (controlsTimeout) {
      window.clearTimeout(controlsTimeout);
      controlsTimeout = null;
    }
  }


  function scheduleControlsHide() {
    clearControlsTimer();
    if (!playing || settingsMenuRendered || markersOpen || pinned) return;
    controlsTimeout = window.setTimeout(() => {
      if (containerEl?.querySelector(":focus-visible")) return;
      showControls = false;
    }, 2400);
  }

  $effect(() => {
    if (pinned) {
      clearControlsTimer();
      showControls = true;
    } else {
      untrack(scheduleControlsHide);
    }
  });

  function surfaceControls() {
    showControls = true;
    scheduleControlsHide();
  }

  function updateBuffered() {
    const video = mediaElement();
    if (!video || duration <= 0) {
      bufferAhead = 0;
      return;
    }
    let bufferedEnd = 0;
    for (let i = 0; i < video.buffered.length; i += 1) {
      const start = video.buffered.start(i);
      const end = video.buffered.end(i);
      if (video.currentTime >= start && video.currentTime <= end) {
        bufferedEnd = end;
        break;
      }
      bufferedEnd = Math.max(bufferedEnd, end);
    }
    bufferAhead = Math.max(0, bufferedEnd - video.currentTime);
  }

  function notifyPlaybackEnded() {
    if (endedTracked) return;
    endedTracked = true;
    onEnded?.();
  }

  // Tracks the actually-playing rung's resolution (for the "Transcoding → 1080p" detail and the Auto
  // label). The selectable tiers themselves are derived from qualityRungs, not from hls.js levels.
  function refreshQualities() {
    if (!player || effectiveMode === "direct") {
      activeQualityLabel = null;
      activeQualityDimensionsLabel = null;
      activeQualityResolutionLabel = null;
      return;
    }
    const qualities = player.qualities?.toArray?.() ?? [];
    const selected = qualities.find((quality) => quality.selected);
    if (!selected) return;
    activeQualityLabel = qualityLabel(selected, qualities.indexOf(selected));
    activeQualityDimensionsLabel = formatDimensions(selected.width, selected.height);
    activeQualityResolutionLabel = resolutionBadge(selected.width, selected.height);
  }

  function refreshAudioTracks() {
    const tracks = player?.audioTracks?.toArray?.() ?? [];
    audioTracks = tracks.map((track, index) => ({
      id: track.id,
      index,
      streamIndex: null,
      label: audioTrackLabel(track, index),
      selected: track.selected,
      source: "native",
    }));
    selectedAudioTrackLabel =
      audioTracks.find((track) => track.selected)?.label ?? audioTracks[0]?.label ?? null;
  }

  function selectAudioTrack(trackOption: AudioTrackOption) {
    if (trackOption.source === "external") {
      if (trackOption.streamIndex !== null) {
        pendingSeekTime = currentTime > 0.25 ? currentTime : null;
        pendingAutoPlay = playing;
        selectedAudioTrackLabel = trackOption.label;
        void onAudioTrackChange?.(trackOption.streamIndex);
      }
      closeMenus();
      return;
    }
    if (trackOption.index < 0) {
      selectedAudioTrackLabel = displayedAudioTrackLabel;
      closeMenus();
      return;
    }
    const track = player?.audioTracks?.toArray?.()[trackOption.index];
    if (!track) return;
    track.selected = true;
    selectedAudioTrackLabel = audioTrackLabel(track, trackOption.index);
    refreshAudioTracks();
    closeMenus();
  }

  // Quality selection swaps the stream source (Direct, server-chosen Auto, or a pinned tier) while
  // holding the playback position; handleCanPlay restores pendingSeekTime once the new stream loads.
  function requestPlaybackMode(nextQualityMode: QualityMode) {
    pendingSeekTime = currentTime > 0.25 ? currentTime : null;
    pendingAutoPlay = playing;
    closeMenus();
    if (nextQualityMode === "direct") {
      playbackMode = "direct";
      qualityMode = "direct";
      selectedRungName = null;
      writeQualityPreference("direct");
      return;
    }
    playbackMode = "hls";
    qualityMode = nextQualityMode;
    if (nextQualityMode === "auto") {
      selectedRungName = null;
      writeQualityPreference("auto");
      return;
    }
    // A specific tier was pinned: stream its variant and remember the cap for future videos.
    selectedRungName = nextQualityMode;
    const rung = qualityRungs.find((candidate) => candidate.name === nextQualityMode);
    writeQualityPreference(rung ? rung.bitrate : "auto");
  }

  function selectSubtitle(id: string | null) {
    if (controlledSubtitleId === undefined) internalSubtitleId = id;
    onActiveSubtitleTrackIdChange?.(id);
    closeMenus();
  }

  function handleAppearanceChange(next: SubtitleAppearance) {
    localAppearance = next;
    writeLocalSubtitleAppearance(next);
  }

  function handleAppearanceReset() {
    localAppearance = null;
    writeLocalSubtitleAppearance(null);
  }

  function togglePlay() {
    if (!player) return;
    const video = mediaElement();
    if (player.paused && video?.paused !== false) void playWithFallback();
    else {
      // Clear any deferred play intent so pausing while the media is still loading actually stays
      // paused (a pending intent would otherwise resume it once 'canplay' fires).
      pendingAutoPlay = false;
      void player.pause();
      mediaElement()?.pause();
      playing = false;
      showControls = true;
      clearControlsTimer();
    }
  }

  let revealingControls = false;

  function handleSurfacePointer(event: PointerEvent) {
    revealingControls = fullChrome && event.pointerType === "touch" && !showControls;
    surfaceControls();
  }

  function handleSurfaceClick(event: MouseEvent) {
    // The first tap after auto-hide reveals the toolbar without pausing the video.
    if (revealingControls && event.detail > 0) {
      revealingControls = false;
      event.preventDefault();
      event.stopPropagation();
      return;
    }

    if (!fullChrome) {
      event.preventDefault();
      event.stopPropagation();
      event.stopImmediatePropagation();
      togglePlay();
    }
  }

  function clearInitialMutedSync() {
    if (!initialMutedSyncTimer) return;
    window.clearTimeout(initialMutedSyncTimer);
    initialMutedSyncTimer = null;
  }

  function syncMutedState(nextMuted: boolean, nextVolume?: number) {
    const video = mediaElement();
    const effectiveVolume = nextVolume ?? volume;
    if (player) {
      player.muted = nextMuted;
      if (nextVolume !== undefined) player.volume = effectiveVolume;
      if (nextMuted) player.setAttribute("muted", "");
      else player.removeAttribute("muted");
    }
    if (video) {
      video.muted = nextMuted;
      video.defaultMuted = nextMuted;
      if (nextVolume !== undefined) video.volume = effectiveVolume;
      if (nextMuted) video.setAttribute("muted", "");
      else video.removeAttribute("muted");
    }
    muted = nextMuted;
    if (nextVolume !== undefined) {
      volume = effectiveVolume;
      if (effectiveVolume > 0) lastNonZeroVolume = effectiveVolume;
    } else {
      volume = player?.volume ?? video?.volume ?? volume;
      if (volume > 0) lastNonZeroVolume = volume;
    }
  }

  function applyInitialMuted() {
    if (!initialMuted || muteTouched) return;
    syncMutedState(true, 0);
  }

  function scheduleInitialMutedSync() {
    if (!initialMuted || muteTouched) return;
    clearInitialMutedSync();
    let attempts = 0;
    const sync = () => {
      if (muteTouched) {
        initialMutedSyncTimer = null;
        return;
      }
      syncVideoElement();
      applyInitialMuted();
      attempts += 1;
      if (attempts < 16) {
        initialMutedSyncTimer = window.setTimeout(sync, 75);
      } else {
        initialMutedSyncTimer = null;
      }
    };
    sync();
  }

  async function playWithFallback() {
    if (!player) return;
    // A cold source (on-demand remux still producing its first segment) has no renderable data yet,
    // so 'canplay'/'playing' won't fire for a while and 'waiting' never fires from a standing start.
    // Surface the loading state immediately on the play intent so the control shows a spinner instead
    // of a dead pause icon over a black frame (otherwise it looks like the click did nothing and users
    // mash the button). 'canplay'/'playing'/'seeked' all clear it once data arrives.
    if ((mediaElement()?.readyState ?? 0) < 3 /* HAVE_FUTURE_DATA */) {
      buffering = true;
    }
    try {
      await player.play();
      const video = mediaElement();
      if (video?.paused) {
        await video.play();
      }
      playRetried = false;
    } catch (error) {
      // A browser can require a new gesture after navigation. Retrying in the
      // background leaves the player spinning, so hand control back to Play.
      if (error instanceof DOMException && error.name === "NotAllowedError") {
        autoPlayBlocked = true;
        pendingAutoPlay = false;
        buffering = false;
        showControls = true;
        return;
      }
      // A play() rejection means the media isn't ready yet ("media not ready"): a direct file still
      // loading its first frames, an on-demand remux producing its first segment, or a load in flight.
      // Do NOT fall back or force a transcode here — that would cancel a remux before it serves a
      // segment (the "play, fail, play again" symptom). Keep the play INTENT alive instead of a single
      // short retry that gives up: defer to 'canplay' so playback starts the moment data arrives,
      // however long that takes, so one press always plays. A short retry also covers the case where
      // the media became ready between the failure and now (so 'canplay' will not fire again). A
      // genuinely undecodable stream surfaces as a media 'error' event, where the decode-gated
      // fallback lives.
      buffering = true;
      pendingAutoPlay = true;
      if (!playRetried) {
        playRetried = true;
        window.setTimeout(() => {
          if (pendingAutoPlay && player && (mediaElement()?.paused ?? player.paused)) {
            void playWithFallback();
          }
        }, 400);
      }
    }
  }

  function applyPlaybackFallback(): boolean {
    const nextMode = fallbackPlaybackModeForError({
      effectiveMode,
      hlsSrc: effectiveHlsSrc,
      directSrc,
      directPlayable: directAvailable,
      directFailed: failedDirectSrc === directSrc,
    });
    if (!nextMode) return false;

    pendingSeekTime = currentTime > 0.25 ? currentTime : null;
    pendingAutoPlay = playing || autoPlay || pendingAutoPlay;
    if (effectiveMode === "direct" && directSrc) {
      failedDirectSrc = directSrc;
      playerNotice = "Direct playback unavailable; trying adaptive HLS.";
    } else {
      playerNotice = "Adaptive playback unavailable; trying direct playback.";
    }
    playbackMode = nextMode;
    qualityMode = nextMode === "direct" ? "direct" : "auto";
    buffering = true;
    return true;
  }

  /**
   * Final recovery tier: when direct↔HLS fallback can no longer help (e.g. the server
   * remuxed a stream this browser can't actually decode, so both the direct file and the
   * copy fail), ask the host to re-negotiate a guaranteed-playable transcode and swap to it
   * in place, preserving position. Returns true when an attempt was kicked off so the caller
   * suppresses the terminal error notice. Runs at most once per source.
   */
  function tryForceTranscodeFallback(): boolean {
    if (!onForceTranscode || forceTranscodeRequested) return false;
    forceTranscodeRequested = true;
    pendingSeekTime = currentTime > 0.25 ? currentTime : null;
    pendingAutoPlay = playing || autoPlay || pendingAutoPlay;
    buffering = true;
    playerNotice = "Switching to a compatible stream…";
    void (async () => {
      let url: string | null = null;
      try {
        url = await onForceTranscode(pendingSeekTime ?? 0);
      } catch {
        url = null;
      }
      if (url && url !== effectiveHlsSrc) {
        // Block direct play and pin to the forced transcode; the source effect reloads it.
        failedDirectSrc = directSrc ?? null;
        forcedTranscodeSrc = url;
        playbackMode = "hls";
        qualityMode = "auto";
      } else {
        playerNotice = "Playback error: no compatible stream is available.";
        buffering = false;
      }
    })();
    return true;
  }

  function seek(delta: number) {
    seekTo(currentTime + delta);
  }

  function seekBy(delta: number) {
    seek(delta);
  }

  function seekTo(time: number) {
    if (!player) return;
    const target = Math.max(0, Math.min(duration || time, time));
    player.currentTime = target;
    const video = mediaElement();
    if (video && Math.abs(video.currentTime - target) > 0.15) {
      video.currentTime = target;
    }
    currentTime = target;
    onTimeUpdate?.(target);
    updateBuffered();
  }

  function toggleMute() {
    muteTouched = true;
    clearInitialMutedSync();
    const video = mediaElement();
    const nextMuted = !(player?.muted || video?.muted || muted);
    syncMutedState(nextMuted, nextMuted ? 0 : lastNonZeroVolume || 1);
  }

  function handleVolumeChange(next: number) {
    muteTouched = true;
    clearInitialMutedSync();
    syncMutedState(next === 0, next);
  }

  function applyPlaybackRate(nextRate: number) {
    if (!player) return;
    player.playbackRate = nextRate;
    playbackRate = nextRate;
    closeMenus();
  }

  function castWindow(): CastWindow | null {
    if (typeof window === "undefined") return null;
    return window as CastWindow;
  }

  function isGoogleCastFrameworkAvailable(): boolean {
    const target = castWindow();
    return Boolean(googleCastFrameworkAvailable || target?.chrome?.cast?.isAvailable);
  }

  function loadGoogleCastFramework(): Promise<boolean> {
    const target = castWindow();
    if (!target || typeof document === "undefined") return Promise.resolve(false);
    if (isGoogleCastFrameworkAvailable()) {
      googleCastFrameworkAvailable = true;
      return Promise.resolve(true);
    }
    if (googleCastFrameworkPromise) return googleCastFrameworkPromise;

    googleCastFrameworkPromise = new Promise<boolean>((resolve) => {
      let settled = false;
      let timeoutId: number;
      const finish = (available: boolean) => {
        if (settled) return;
        settled = true;
        window.clearTimeout(timeoutId);
        googleCastFrameworkAvailable = available;
        resolve(available);
      };
      const previousCallback = target.__onGCastApiAvailable;
      target.__onGCastApiAvailable = (available: boolean) => {
        previousCallback?.(available);
        finish(Boolean(available));
      };
      timeoutId = window.setTimeout(
        () => finish(Boolean(target.chrome?.cast?.isAvailable)),
        10000,
      );
      let script = document.querySelector<HTMLScriptElement>(
        `script[src="${GOOGLE_CAST_SENDER_URL}"]`,
      );
      if (!script) {
        script = document.createElement("script");
        script.src = GOOGLE_CAST_SENDER_URL;
        script.async = true;
        document.head.appendChild(script);
      }
      script.addEventListener("error", () => finish(false), { once: true });
      script.addEventListener(
        "load",
        () => {
          if (target.chrome?.cast?.isAvailable) finish(true);
        },
        { once: true },
      );
    }).finally(() => {
      googleCastFrameworkPromise = null;
    });

    return googleCastFrameworkPromise;
  }

  async function requestCast(event: MouseEvent) {
    if (!player) return;
    const remote = (player as unknown as {
      remoteControl?: {
        requestAirPlay?: (trigger?: Event) => void;
        requestGoogleCast?: (trigger?: Event) => void;
      };
    }).remoteControl;
    if (!remote?.requestAirPlay && !remote?.requestGoogleCast) {
      playerNotice = "Casting is not available for this player.";
      return;
    }
    if ("WebKitPlaybackTargetAvailabilityEvent" in window) {
      if (remote.requestAirPlay) {
        playerNotice = null;
        remote.requestAirPlay(event);
        return;
      }
      playerNotice = "AirPlay is not available for this player.";
      return;
    }

    if (!remote.requestGoogleCast) {
      playerNotice = "Google Cast is not available for this player.";
      return;
    }

    if (!(await loadGoogleCastFramework())) {
      playerNotice = "Google Cast is not available for this browser.";
      return;
    }
    try {
      remote.requestGoogleCast(event);
      playerNotice = null;
      return;
    } catch (error) {
      console.error("ERROR MediaPlayer [vidstack] Google Cast request failed", error);
      playerNotice = "Google Cast is not available for this browser.";
    }
  }

  function openSettings(view: SettingsView = "root") {
    settingsView = view;
    settingsMenuRendered = true;
    surfaceControls();
  }

  function closeSettings() {
    settingsMenuRendered = false;
    settingsView = "root";
    scheduleControlsHide();
  }

  function syncFullscreen() {
    const next = Boolean(containerEl && (isDocumentFullscreen(containerEl) || containerEl.getAttribute("popover") === "manual"));
    if (next === fullscreen) return;
    fullscreen = next;
    rotation = 0;
    closeMenus();
    surfaceControls();
    if (!next) {
      requestAnimationFrame(() => containerEl?.scrollIntoView?.({ block: "nearest" }));
    }
    if (!next || !containerEl?.contains(document.activeElement)) {
      fullscreenButton?.focus({ preventScroll: true });
    }
  }

  function leaveFullscreen() {
    if (containerEl?.getAttribute("popover") === "manual") {
      containerEl.hidePopover();
      containerEl.removeAttribute("popover");
      syncFullscreen();
    } else {
      exitDocumentFullscreen();
    }
  }

  function handleFullscreenKey(event: KeyboardEvent) {
    if (event.defaultPrevented) return;
    if (event.key === "Escape" && filters.open && !settingsMenuRendered && !markersOpen) {
      event.preventDefault();
      filters.setOpen(false);
      return;
    }
    if (containerEl?.getAttribute("popover") !== "manual") return;
    if (event.key === "Escape" && !settingsMenuRendered && !markersOpen && !filters.open) {
      event.preventDefault();
      leaveFullscreen();
      return;
    }

    // A viewport popover stays in the page's tab order. Wrap at the visible
    // controls so Tab never lands on an obscured detail action or sidebar.
    if (event.key !== "Tab") return;
    const controls = Array.from(containerEl.querySelectorAll<HTMLElement>(
      'button:enabled, [tabindex="0"]',
    )).filter(el => el.tabIndex >= 0 && el.getClientRects().length > 0);
    const first = controls.at(0);
    const last = controls.at(-1);
    const boundary = event.shiftKey ? first : last;
    if (document.activeElement === boundary || !containerEl.contains(document.activeElement)) {
      event.preventDefault();
      (event.shiftKey ? last : first)?.focus({ preventScroll: true });
    }
  }

  async function toggleFullscreen() {
    if (fullscreen || isDocumentFullscreen()) {
      leaveFullscreen();
      return;
    }
    if (!containerEl) return;
    const entered = await enterMediaFullscreen(containerEl, mediaElement());
    syncFullscreen();
    playerNotice = entered ? null : "Fullscreen is not available for this browser.";
  }

  function updateTimelineHover(clientX: number, rect: DOMRect) {
    if (duration <= 0) {
      timelineHover = null;
      return;
    }
    const percent = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width));
    const time = percent * duration;
    const windowSec = Math.max(duration * 0.01, 1.5);
    const markerTitles = markers
      .filter((marker) => Math.abs(marker.time - time) <= windowSec)
      .map((marker) => marker.title);
    const chapterTitle = findTimelineChapterTitle(markerChapterCues, time);
    timelineHover = { chapterTitle, markerTitles, percent: percent * 100, time };
  }

  function removeMarkerChapterTrack(target: MediaPlayerElement) {
    const existing = markerChaptersTrack ?? target.textTracks.getById(MARKER_CHAPTERS_TRACK_ID);
    if (existing) target.textTracks.remove(existing);
    markerChaptersTrack = null;
  }

  function setMarkerChapterTrack(target: MediaPlayerElement, cues: readonly VTTCueInit[]) {
    removeMarkerChapterTrack(target);
    if (cues.length === 0) return;

    const track = new TextTrack({
      id: MARKER_CHAPTERS_TRACK_ID,
      kind: "chapters",
      label: "Markers",
      default: true,
    });
    for (const cue of cues) {
      track.addCue(new window.VTTCue(cue.startTime, cue.endTime, cue.text));
    }
    target.textTracks.add(track);
    markerChaptersTrack = track;
  }

  function syncMarkerChapterTrack() {
    if (!player?.textTracks) return;
    setMarkerChapterTrack(player, markerChapterCues);
  }

  function handleFilmStripInteraction(active: boolean) {
    if (active) {
      clearControlsTimer();
      showControls = pinned;
      closeMenus();
    }
  }

  function wait(ms: number) {
    return new Promise((resolve) => window.setTimeout(resolve, ms));
  }

  function updateActiveCue() {
    if (!activeSubtitleId || activeTrackCues.length === 0) {
      if (activeCueText !== null) {
        activeCueText = null;
        onActiveCueChange?.(null);
      }
      return;
    }
    const cue = activeTrackCues.find((candidate) => (
      currentTime >= candidate.start && currentTime < candidate.end
    ));
    const text = cue?.text.replace(/<[^>]+>/g, "") || null;
    if (text === activeCueText) return;
    activeCueText = text;
    onActiveCueChange?.(cue && text ? { start: cue.start, end: cue.end, text } : null);
  }

  $effect(() => {
    handle = {
      seekTo,
      seekBy,
      toggleMute,
      togglePlay,
    };
  });

  $effect(() => {
    const nextKey = `${src ?? ""}|${directSrc ?? ""}|${defaultPlaybackMode ?? ""}|${directPlayable ? "direct" : "adaptive"}`;
    if (nextKey === lastSourceKey) return;
    lastSourceKey = nextKey;
    rotation = 0;
    failedDirectSrc = null;
    forcedTranscodeSrc = null;
    forceTranscodeRequested = false;
    playRetried = false;
    autoPlayBlocked = false;
    // Re-apply this device's saved quality choice so a pinned cap follows the viewer across videos.
    const sourcePolicy = resolveInitialVideoPlayerSourcePolicy({
      src,
      directSrc,
      defaultPlaybackMode,
      directAvailable,
      savedQuality: readQualityPreference(),
      qualityRungs,
    });
    playbackMode = sourcePolicy.playbackMode;
    qualityMode = sourcePolicy.qualityMode;
    selectedRungName = sourcePolicy.selectedRungName;
    duration = propDuration ?? 0;
    currentTime = normalizeInitialPlaybackTime(initialTime, duration);
    bufferAhead = 0;
    playerNotice = null;
    activeQualityLabel = null;
    playTracked = false;
    endedTracked = false;
    muteTouched = false;
    lastNonZeroVolume = 1;
    autoSelected = false;
    scheduleInitialMutedSync();
  });

  $effect(() => {
    const nextSrc = requestedPlayerSrc;
    if (!nextSrc) {
      hlsReadySrc = undefined;
      return;
    }

    const statusUrl = effectiveMode === "hls" ? hlsStatusUrlForSrc(nextSrc) : null;
    if (!statusUrl) {
      hlsReadySrc = nextSrc;
      return;
    }

    let cancelled = false;
    hlsReadySrc = undefined;
    buffering = true;
    playerNotice = "Preparing adaptive stream...";

    const poll = async () => {
      while (!cancelled) {
        try {
          const response = await fetch(statusUrl, { cache: "no-store" });
          if (!response.ok) {
            throw new Error(`HLS status failed (${response.status})`);
          }
          const status = (await response.json()) as HlsStatus;
          if (status.state === "ready") {
            if (!cancelled) {
              hlsReadySrc = nextSrc;
              playerNotice = null;
            }
            return;
          }
          if (status.state === "error") {
            throw new Error(status.error ?? "HLS generation failed");
          }
        } catch (error) {
          if (!cancelled) {
            playerNotice = error instanceof Error ? error.message : String(error);
            buffering = false;
          }
          return;
        }
        await wait(HLS_RETRY_AFTER_SECONDS * 1000);
      }
    };

    void poll();

    return () => {
      cancelled = true;
    };
  });

  $effect(() => {
    if (propDuration && propDuration > duration) duration = propDuration;
  });

  $effect(() => {
    const el = player;
    const cues = markerChapterCues;
    if (!el?.textTracks) return;

    setMarkerChapterTrack(el, cues);
    return () => removeMarkerChapterTrack(el);
  });

  $effect(() => {
    const playlist = trickplayPlaylist;
    timelineTrickplayFrames = null;
    timelineTrickplayError = false;
    if (!playlist) return;

    let cancelled = false;
    loadTrickplayFrames(playlist)
      .then((frames) => {
        if (!cancelled) timelineTrickplayFrames = frames;
      })
      .catch(() => {
        if (!cancelled) timelineTrickplayError = true;
      });

    return () => {
      cancelled = true;
    };
  });

  $effect(() => {
    const nextAutoSelectionKey = [
      subtitleDefaults?.autoEnable ? "auto" : "manual",
      subtitleDefaults?.preferredTerms
        .map((term) => `${term.term}:${term.weight}`)
        .join("|") ?? "",
      subtitleTracks
        .map((track) => `${track.id}:${track.language}:${track.label ?? ""}`)
        .join("|"),
    ].join("::");
    if (nextAutoSelectionKey !== autoSelectionKey) {
      autoSelectionKey = nextAutoSelectionKey;
      autoSelected = false;
    }

    if (autoSelected) return;
    if (subtitleChoiceLocked) return;
    if (controlledSubtitleId !== undefined && controlledSubtitleId !== null) return;
    if (!subtitleDefaults?.autoEnable || subtitleTracks.length === 0) return;
    const picked = pickPreferredSubtitleTrack(
      subtitleTracks.map((track) => ({
        id: track.id,
        language: track.language,
        label: track.label,
        isDefault: track.isDefault,
      })),
      subtitleDefaults.preferredTerms,
    );
    if (picked) {
      autoSelected = true;
      selectSubtitle(picked);
    }
  });

  $effect(() => {
    if (!activeSubtitleId) {
      activeTrackCues = [];
      activeCueText = null;
      onActiveCueChange?.(null);
      return;
    }
    const track = subtitleTracks.find((candidate) => candidate.id === activeSubtitleId);
    if (!track || isAssTrackActive(track.id, subtitleTracks)) {
      activeTrackCues = [];
      activeCueText = null;
      onActiveCueChange?.(null);
      return;
    }

    let cancelled = false;
    fetchVideoSubtitleCues(track)
      .then(({ cues }) => {
        if (!cancelled) activeTrackCues = cues;
      })
      .catch(() => {
        if (!cancelled) activeTrackCues = [];
      });
    return () => {
      cancelled = true;
    };
  });

  $effect(() => {
    currentTime;
    activeTrackCues;
    activeSubtitleId;
    updateActiveCue();
  });

  $effect(() => {
    const el = player;
    if (!el) return;
    scheduleInitialMutedSync();

    const listeners: Array<[string, EventListener]> = [
      ["provider-change", handleProviderChange],
      ["can-play", handleCanPlay],
      ["time-update", handleTimeUpdate],
      ["play", handlePlay],
      ["playing", handlePlaying],
      ["pause", handlePause],
      ["ended", handleEnded],
      ["waiting", handleWaiting],
      ["seeking", handleWaiting],
      ["seeked", handleSeeked],
      ["volume-change", handleVolumeChangeEvent],
      ["rate-change", handleRateChange],
      ["progress", handleProgress],
      ["audio-tracks-change", handleAudioTracksChange],
      ["audio-track-change", handleAudioTrackChange],
      ["qualities-change", handleQualitiesChange],
      ["quality-change", handleQualityChange],
      ["error", handleError],
    ];

    for (const [type, listener] of listeners) el.addEventListener(type, listener);
    return () => {
      for (const [type, listener] of listeners) el.removeEventListener(type, listener);
    };
  });

  $effect(() => {
    const video = videoEl;
    if (!video) return;
    scheduleInitialMutedSync();
    const onProgress = () => updateBuffered();
    const onNativeTimeUpdate = () => {
      currentTime = video.currentTime;
      onTimeUpdate?.(video.currentTime);
      updateBuffered();
    };
    const onLoadedMetadata = () => {
      duration = Math.max(video.duration || 0, propDuration ?? 0);
      updateBuffered();
    };
    const onNativePlay = () => {
      playing = true;
      endedTracked = false;
      onPlaybackActive?.();
      if (!playTracked) {
        playTracked = true;
        onPlayStarted?.();
      }
      scheduleControlsHide();
    };
    const onNativePlaying = () => {
      buffering = false;
      playing = true;
      scheduleControlsHide();
    };
    const onNativePause = () => {
      playing = false;
      onPlaybackPaused?.();
      showControls = true;
      clearControlsTimer();
    };
    const onNativeEnded = () => {
      playing = false;
      showControls = true;
      clearControlsTimer();
      notifyPlaybackEnded();
    };
    const onNativeWaiting = () => {
      buffering = true;
    };
    const onNativeSeeked = () => {
      buffering = false;
      playing = !video.paused;
      updateBuffered();
    };
    const onNativeVolumeChange = () => {
      muted = video.muted || video.volume === 0;
      volume = video.volume;
    };
    const onNativeRateChange = () => {
      playbackRate = video.playbackRate;
    };
    video.addEventListener("timeupdate", onNativeTimeUpdate);
    video.addEventListener("progress", onProgress);
    video.addEventListener("loadedmetadata", onLoadedMetadata);
    video.addEventListener("play", onNativePlay);
    video.addEventListener("playing", onNativePlaying);
    video.addEventListener("pause", onNativePause);
    video.addEventListener("ended", onNativeEnded);
    video.addEventListener("waiting", onNativeWaiting);
    video.addEventListener("seeking", onNativeWaiting);
    video.addEventListener("seeked", onNativeSeeked);
    video.addEventListener("volumechange", onNativeVolumeChange);
    video.addEventListener("ratechange", onNativeRateChange);
    return () => {
      video.removeEventListener("timeupdate", onNativeTimeUpdate);
      video.removeEventListener("progress", onProgress);
      video.removeEventListener("loadedmetadata", onLoadedMetadata);
      video.removeEventListener("play", onNativePlay);
      video.removeEventListener("playing", onNativePlaying);
      video.removeEventListener("pause", onNativePause);
      video.removeEventListener("ended", onNativeEnded);
      video.removeEventListener("waiting", onNativeWaiting);
      video.removeEventListener("seeking", onNativeWaiting);
      video.removeEventListener("seeked", onNativeSeeked);
      video.removeEventListener("volumechange", onNativeVolumeChange);
      video.removeEventListener("ratechange", onNativeRateChange);
    };
  });

  onMount(() => {
    mediaMounted = true;
    document.addEventListener("fullscreenchange", syncFullscreen);
    window.addEventListener("keydown", handleFullscreenKey);
    document.addEventListener("webkitfullscreenchange", syncFullscreen);
    directCapabilityProbe = document.createElement("video");
    localAppearance = readLocalSubtitleAppearance();
    syncVideoElement();
    scheduleInitialMutedSync();
    if (showCastControls && fullChrome) void loadGoogleCastFramework();

    const shortcuts = createVideoKeyboardHandler({ togglePlay, seek, toggleMute, toggleFullscreen });
    const handleKey = (event: KeyboardEvent) => {
      if (!filters.open) shortcuts(event);
    };

    if (enableKeyboardShortcuts) {
      window.addEventListener("keydown", handleKey);
    }
    return () => {
      document.removeEventListener("fullscreenchange", syncFullscreen);
      window.removeEventListener("keydown", handleFullscreenKey);
      document.removeEventListener("webkitfullscreenchange", syncFullscreen);
      abortVideoElementLoad(mediaElement());
      clearControlsTimer();
      clearInitialMutedSync();
      if (enableKeyboardShortcuts) {
        window.removeEventListener("keydown", handleKey);
      }
      onActiveCueChange?.(null);
    };
  });

  function handleProviderChange(event: Event) {
    const provider = (event as MediaProviderChangeEvent).detail;
    if (isHLSProvider(provider)) {
      // Attach the bundled engine synchronously. While a remote engine loads, Chromium
      // can start native HLS and consume the bookmark before the provider replaces it.
      provider.library = Hls;
      provider.config = {
        ...adaptiveHlsBufferConfig(),
      };
    }
    syncVideoElement();
    scheduleInitialMutedSync();
  }

  function handleCanPlay(event: Event) {
    const detail = (event as MediaCanPlayEvent).detail;
    duration = Math.max(detail.duration || 0, propDuration ?? 0);
    buffering = false;
    syncVideoElement();
    scheduleInitialMutedSync();
    refreshQualities();
    refreshAudioTracks();
    syncMarkerChapterTrack();
    updateBuffered();
    onCanPlay?.();
    if (pendingSeekTime !== null) {
      player!.currentTime = Math.min(duration || pendingSeekTime, pendingSeekTime);
      pendingSeekTime = null;
    }
    if ((pendingAutoPlay || autoPlay) && player?.paused) {
      pendingAutoPlay = false;
      void playWithFallback();
    }
  }

  function handleTimeUpdate(event: Event) {
    const detail = (event as MediaTimeUpdateEvent).detail;
    currentTime = detail.currentTime;
    onTimeUpdate?.(detail.currentTime);
    updateBuffered();
  }

  function handlePlay(_event: Event) {
    playing = true;
    endedTracked = false;
    onPlaybackActive?.();
    // Mirror playWithFallback: if playback starts before there is renderable data (cold remux),
    // keep the loading spinner up rather than flashing to a pause icon over a black frame.
    if ((mediaElement()?.readyState ?? 0) < 3 /* HAVE_FUTURE_DATA */) {
      buffering = true;
    }
    if (!playTracked) {
      playTracked = true;
      onPlayStarted?.();
    }
    scheduleControlsHide();
  }

  function handlePlaying(_event: Event) {
    buffering = false;
    playing = true;
    scheduleControlsHide();
  }

  function handlePause(_event: Event) {
    playing = false;
    onPlaybackPaused?.();
    showControls = true;
    clearControlsTimer();
  }

  function handleEnded(_event: Event) {
    playing = false;
    showControls = true;
    clearControlsTimer();
    notifyPlaybackEnded();
  }

  function handleWaiting(_event: Event) {
    buffering = true;
  }

  function handleSeeked(_event: Event) {
    buffering = false;
    playing = player ? !player.paused : false;
  }

  function handleVolumeChangeEvent(_event: Event) {
    const video = mediaElement();
    muted = Boolean(player?.muted || video?.muted || player?.volume === 0 || video?.volume === 0);
    volume = player?.volume ?? video?.volume ?? volume;
    if (volume > 0) lastNonZeroVolume = volume;
  }

  function handleRateChange(_event: Event) {
    if (player) playbackRate = player.playbackRate;
  }

  function handleProgress(_event: Event) {
    updateBuffered();
  }

  function handleAudioTracksChange(_event: Event) {
    refreshAudioTracks();
  }

  function handleAudioTrackChange(_event: Event) {
    refreshAudioTracks();
  }

  function handleQualitiesChange(_event: Event) {
    refreshQualities();
  }

  function handleQualityChange(_event: Event) {
    refreshQualities();
  }

  function handleError(event: Event) {
    const detail = (event as MediaErrorEvent).detail;
    const message = detail instanceof Error
      ? detail.message
      : (detail as { message?: string } | null)?.message ?? "Playback failed.";
    if (applyPlaybackFallback()) return;
    // Only escalate to a re-negotiated transcode when the browser genuinely cannot decode the
    // stream. A transient/network error here would otherwise tear down a working remux.
    if (isFatalVideoDecodeError(detail) && tryForceTranscodeFallback()) return;
    playerNotice = `${effectiveMode === "direct" ? "Direct" : "Adaptive"} playback error: ${message}`;
    buffering = false;
  }
</script>

<div class="space-y-1" data-testid="vidstack-video-player">
  <!-- svelte-ignore a11y_no_static_element_interactions, a11y_click_events_have_key_events -->
  <div
    bind:this={containerEl}
    data-rotation={rotation}
    class:fullscreen
    class:has-captions={fullChrome && Boolean(activeSubtitleId)}
    style:--picture-angle="{rotation}deg"
    onfocusin={surfaceControls}
    onfocusout={scheduleControlsHide}
    class="prismedia-player-surface relative surface-media-well bg-black"
    onmousemove={surfaceControls}
    onclickcapture={handleSurfaceClick}
    onpointerleave={(event) => {
      if (event.pointerType === "mouse" && playing && !settingsMenuRendered && !markersOpen && !pinned && !containerEl?.querySelector(":focus-visible")) showControls = false;
    }}
    onpointerdowncapture={handleSurfacePointer}
  >
    <PictureFilter settings={filters.settings} bind:filter={localFilter} />
    <div class="player-layout" class:editing={filters.open}>
    <div class="player-viewport" class:pinned>
    {#if playerSrc && mediaMounted}
      <!--
        preferNativeHLS reorders vidstack's loaders so the plain <video> element is tried before
        hls.js. Keep that preference scoped to Apple WebKit: recent Chromium can optimistically
        report native HLS support and then fail to load the playlist, bypassing hls.js entirely.

        This is a correctness fix, not a preference. Stream-copied HEVC keeps the source's GOP
        structure, and most HEVC encodes are open-GOP: many segments begin on a CRA picture whose
        RASL leading pictures present before it and reference the previous segment. hls.js appends
        such a fragment on its own and WebKit's MSE decoder fails on it, producing a stall, a buffer
        flush, and an endless re-fetch of that one segment. Native HLS handles the same bytes
        correctly — measured: on a seek into a CRA segment AVFoundation fetches the PRECEDING segment
        first to recover the references, then plays through without a single repeat request.
      -->
      <!-- svelte-ignore a11y_click_events_have_key_events -->
      <media-player
        class="prismedia-media-engine"
        class:has-picture-tools={filterEntityId && !fullscreen}
        title={mediaTitle || "Prismedia video"}
        artist={mediaArtist || undefined}
        src={playerSrc}
        poster={poster}
        streamType="on-demand"
        crossOrigin
        playsInline
        preferNativeHLS={preferNativeHLS || undefined}
        load={mediaLoadStrategy}
        preload="metadata"
        posterLoad="eager"
        autoPlay={autoPlay}
        loop={autoRepeat}
        muted={initialMuted}
        bind:this={player}
        onclick={(event) => {
          if (!fullChrome) {
            event.preventDefault();
            event.stopPropagation();
            event.stopImmediatePropagation();
            togglePlay();
            return;
          }
          if (event.target === event.currentTarget || event.target instanceof HTMLVideoElement) {
            togglePlay();
          }
        }}
      >
        <media-provider style:--picture-filter={pictureFilter || localFilter || "none"}>
          {#if poster}
            <media-poster class="vds-poster" src={poster} alt="Video poster"></media-poster>
          {/if}
        </media-provider>
        <VideoTimeline
          {bufferedProgressPercent}
          {fullChrome}
          onHover={updateTimelineHover}
          onHoverEnd={() => (timelineHover = null)}
          {playbackProgressPercent}
          {showControls}
          {timelineHover}
          {timelinePreviewFrame}
          {timelinePreviewSpriteDims}
        />
      </media-player>
    {:else if requestedPlayerSrc}
      <div class="prismedia-media-engine flex items-center justify-center">
        <Loader class="h-5 w-5 animate-spin text-white/40" />
      </div>
    {:else}
      <div class="flex aspect-video items-center justify-center bg-surface-1">
        <div class="text-center">
          <Play class="mx-auto mb-3 h-16 w-16 text-text-disabled" />
          <p class="text-sm text-text-muted">No video source</p>
          <p class="mt-1 text-xs text-text-disabled">Video playback will appear here</p>
        </div>
      </div>
    {/if}

    <VideoSubtitleOverlay
      {activeCueText}
      {appearance}
      assTrack={assTrackForRender}
      showTextCue={showTextSubtitleCue}
      controlsVisible={fullChrome && showControls}
      videoEl={videoEl ?? null}
    />

    {#if fullChrome}
      <VideoStatusBar
        audioFormatLabel={activeAudioFormatLabel}
        title={fullscreen ? mediaTitle || "Prismedia video" : null}
        bufferSeconds={buffering ? bufferAhead : null}
        dynamicRangeLabel={dynamicRangeLabel}
        methodDetail={playbackMethodDetail}
        methodHint={playbackMethodHint}
        methodLabel={playbackMethodLabel}
        playbackMethod={playbackMethod}
        {playerNotice}
        resolutionLabel={resolutionBadgeLabel}
        {showControls}
        videoDetail={videoBadgeDetail}
      />

      <div class="player-control-bar" class:concealed={!showControls}>
        <div class="player-toolbar">
          <div class="transport">
            <VideoTransportControls {buffering} {playing} onSeek={seek} onTogglePlay={togglePlay} />
          </div>

          <Button variant="ghost" size="icon-lg" type="button" onclick={toggleMute}
            aria-label={muted ? "Unmute" : "Mute"} title={muted ? "Unmute" : "Mute"}>
            {#if muted}<VolumeX />{:else}<Volume2 />{/if}
          </Button>
          <div class="volume-slider">
            <Slider type="single" min={0} max={1} step={0.05} value={muted ? 0 : volume} onValueChange={handleVolumeChange} thumbLabel="Volume" class="w-20" />
          </div>
          <span class="player-clock text-mono-tabular">{formatTime(currentTime)} / {formatTime(duration)}</span>

          <div class="player-tools">
            <div class="secondary-tools">
            {#if filterEntityId}
              <div class="picture-tools">
                <PictureFilterMenu {filters} />
              </div>
            {/if}
            {#if markers.length}
              <Popover.Root open={markersOpen} onOpenChange={next => { markersOpen = next; surfaceControls(); }}>
                <Popover.Trigger aria-label="Markers" title="Markers" class={buttonVariants({ variant: "ghost", size: "icon-lg" })}>
                  <ListVideo />
                </Popover.Trigger>
                <Popover.Content side="top" align="end" aria-label="Markers" class="gap-0 p-1"
                  portalProps={{ to: fullscreen ? containerEl : undefined }}>
                  {#each orderedMarkers as marker (marker.id)}
                    <Button variant="ghost" type="button" data-testid="video-marker-chip"
                      class="h-auto min-h-11 justify-start gap-3 px-3 py-2 text-left whitespace-normal aria-[current=true]:bg-surface-3"
                      aria-current={currentMarker === marker ? "true" : undefined}
                      aria-label={`Seek to ${marker.title}`}
                      onclick={() => {
                        markersOpen = false;
                        seekTo(marker.time);
                        onMarkerClick?.(marker);
                        surfaceControls();
                      }}>
                      <span class="text-mono-tabular text-xs text-text-muted">{formatTime(marker.time)}</span>
                      <span class="min-w-0 break-words">{marker.title}</span>
                    </Button>
                  {/each}
                </Popover.Content>
              </Popover.Root>
            {/if}
            {#if subtitleTracks.length > 0 && onTranscriptSidecarToggle}
              <Button variant="ghost" size="icon-lg" type="button"
                onclick={() => {
                  if (fullscreen) leaveFullscreen();
                  onTranscriptSidecarToggle();
                }}
                aria-label={isTranscriptSidecarOpen ? "Hide transcript sidecar" : "Show transcript sidecar"}
                title={fullscreen ? "Return to the page and toggle transcript" : "Toggle transcript"}
                aria-pressed={isTranscriptSidecarOpen}>
                <PanelRightOpen />
              </Button>
            {/if}
            </div>
            <VideoSettingsMenu
              activeQualityLabel={activeQualityLabel}
              activeSubtitleId={activeSubtitleId}
              {activeSubtitleLabel}
              {appearance}
              open={settingsMenuRendered}
              portalTarget={fullscreen ? containerEl : null}
              {displayedAudioTrackLabel}
              {displayedAudioTracks}
              {localAppearance}
              onAppearanceChange={handleAppearanceChange}
              onAppearanceReset={handleAppearanceReset}
              onClose={closeSettings}
              onOpenView={openSettings}
              onPlaybackRateChange={applyPlaybackRate}
              onQualityChange={requestPlaybackMode}
              onSelectAudioTrack={selectAudioTrack}
              onSelectSubtitle={selectSubtitle}
              onViewChange={(view) => (settingsView = view)}
              {playbackRate}
              {qualityMode}
              {qualityOptions}
              selectedQualityLabel={selectedQualityLabel}
              {subtitleTracks}
              view={settingsView}
            />
            {#if showCastControls}
              <Button variant="ghost" size="icon-lg" type="button"
                onclick={(event) => void requestCast(event)} aria-label="Cast" title="Cast">
                <Cast />
              </Button>
            {/if}
            {#if fullscreen}
              <Button variant="ghost" size="icon-lg" type="button"
                onclick={() => { rotation = (rotation + 90) % 360; surfaceControls(); }}
                aria-label="Rotate video clockwise" title="Rotate video clockwise">
                <RotateCwSquare />
              </Button>
              <span class="sr-only" aria-live="polite">{rotation}°</span>
            {/if}
            <Button bind:ref={fullscreenButton} variant="ghost" size="icon-lg" type="button" onclick={() => void toggleFullscreen()}
              title={fullscreen ? "Exit fullscreen" : "Fullscreen"} aria-label={fullscreen ? "Exit fullscreen" : "Fullscreen"}>
              {#if fullscreen}<Minimize />{:else}<Maximize />{/if}
            </Button>
          </div>
        </div>
      </div>
    {/if}
    </div>
    {#if filters.open}
      <div class="picture-dock">
        <PictureFilterMenu {filters} inspector itemLabel="This video" />
      </div>
    {/if}
    </div>
  </div>

  {#if fullChrome && hasFilmStrip}
    <div class="border border-border-subtle bg-black overflow-hidden">
      <FilmStrip
        playlistUrl={trickplayPlaylist!}
        videoEl={videoEl ?? null}
        currentTime={currentTime}
        {duration}
        onSeek={seekTo}
        {markers}
        onStripInteractionChange={handleFilmStripInteraction}
      />
    </div>
  {/if}
</div>

<style>
  .prismedia-player-surface {
    --player-chrome-inline-padding: 0.75rem;
    --player-button-size: 2.75rem;
    --player-chrome-bottom: 0.375rem;
    container: player / inline-size;
    scroll-margin-block-start: var(--prismedia-canvas-header-height, 3.5rem);
  }

  .player-layout, .player-viewport {
    width: 100%;
    min-width: 0;
    min-height: 0;
    aspect-ratio: inherit;
    position: relative;
  }

  .player-viewport {
    container-type: inline-size;
  }

  .fullscreen .player-layout, .fullscreen .player-viewport {
    height: 100%;
  }

  .fullscreen .player-viewport {
    container-type: size;
  }

  .player-layout.editing {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: auto minmax(14rem, min(35rem, 100dvh - 25rem));
  }

  .fullscreen .player-layout.editing {
    grid-template-rows: minmax(0, 1fr) min(36rem, 56dvh);
  }

  .picture-dock {
    contain: size;
    border-block-start: 1px solid var(--color-border-subtle);
  }

  @container player (min-width: 44rem) {
    .player-layout.editing, .fullscreen .player-layout.editing {
      grid-template-rows: minmax(0, 1fr);
      grid-template-columns: minmax(0, 1fr) min(40%, 25rem);
    }

    .prismedia-player-surface:not(.fullscreen) .player-layout.editing {
      aspect-ratio: 16 / 9;
      min-height: min(35rem, 78dvh);
      max-height: max(35rem, 100dvh - 10rem);
    }

    .editing .player-viewport {
      aspect-ratio: auto;
      container-type: size;
    }

    .editing .picture-dock {
      border-block-start: 0;
      border-inline-start: 1px solid var(--color-border-subtle);
    }

    .editing .prismedia-media-engine {
      aspect-ratio: auto;
      height: 100%;
      max-width: none;
    }
  }

  .prismedia-media-engine {
    -webkit-tap-highlight-color: transparent;
    aspect-ratio: 16 / 9;
    background: #000;
    color: #f2eee7;
    display: block;
    margin-inline: auto;
    max-width: calc((100dvh - 14rem) * 16 / 9);
    position: relative;
    width: 100%;
  }

  .player-control-bar {
    position: absolute;
    inset: 0;
    display: flex;
    align-items: flex-end;
    pointer-events: none;
    z-index: 20;
    transition: opacity var(--duration-normal);
    background: linear-gradient(to top, rgb(0 0 0 / 85%), transparent min(100%, 10rem));
  }

  .player-toolbar, .player-tools {
    display: flex;
    align-items: center;
    pointer-events: auto;
  }

  .player-toolbar {
    width: 100%;
    padding: 0 var(--player-chrome-inline-padding) var(--player-chrome-bottom);
  }

  .player-tools {
    margin-inline-start: auto;
  }

  .secondary-tools { display: contents; }

  .picture-tools {
    display: flex;
    align-items: center;
  }

  @container (width < 50rem) {
    .picture-tools {
      position: absolute;
      inset: env(safe-area-inset-top) var(--player-chrome-inline-padding) auto auto;
    }
  }

  @container (width < 40rem) {
    .player-toolbar:has(.picture-tools :global(button)) .player-clock {
      top: calc(env(safe-area-inset-top) + var(--player-button-size));
    }
  }

  @container (width < 27rem) {
    .prismedia-media-engine.has-picture-tools {
      min-height: 15rem;
    }
  }

  @container (width < 21.25rem) {
    .player-toolbar {
      padding-inline: 0.25rem;
    }
  }

  .player-toolbar :global(button) {
    width: var(--player-button-size);
    height: var(--player-button-size);
  }

  .player-toolbar :global(button > svg) {
    width: 1.125rem;
    height: 1.125rem;
  }

  .transport {
    position: absolute;
    left: 50%;
    top: min(47%, calc(50% - 1.5rem));
    transform: translate(-50%, -50%);
  }

  @container (width < 40rem) {
    .has-captions:not(.fullscreen) .prismedia-media-engine {
      min-height: 16rem;
    }

    .has-captions:not(.fullscreen) .transport {
      top: 24%;
    }
  }

  @container (width < 40rem) and (min-height: 24rem) {
    .transport {
      top: auto;
      bottom: calc(var(--player-chrome-bottom) + var(--player-button-size) + 2.5rem);
      transform: translateX(-50%);
    }
  }

  /* Editing needs an unobstructed preview, including while paused. */
  @container (width < 40rem) {
    .pinned .player-toolbar {
      --player-button-size: min(2.75rem, (100cqw - 1.5rem) / 8);
      padding-inline: 0.5rem;
    }
    .pinned .player-toolbar .transport {
      position: static;
      transform: none;
    }
    .editing .secondary-tools {
      position: absolute;
      display: flex;
      inset: env(safe-area-inset-top) var(--player-chrome-inline-padding) auto auto;
    }
    .editing .secondary-tools .picture-tools {
      position: static;
      order: 1;
    }
  }

  .player-clock {
    position: absolute;
    inset: max(0.75rem, env(safe-area-inset-top)) var(--player-chrome-inline-padding) auto auto;
    font-size: 0.72rem;
    white-space: nowrap;
  }

  .volume-slider { display: none; }

  .concealed {
    opacity: 0;
  }

  .concealed .player-toolbar, .concealed .player-tools { pointer-events: none; }

  @container (min-width: 40rem) {
    .transport {
      position: static;
      transform: none;
      margin-right: 0.5rem;
    }
    .player-clock {
      position: static;
      margin-left: 0.625rem;
      font-size: 0.75rem;
      white-space: nowrap;
    }
  }

  @container (min-width: 46rem) {
    .volume-slider { display: flex; margin-inline: 0.375rem; }
    .player-tools { gap: 0.25rem; }
  }

  .prismedia-player-surface,
  .prismedia-media-engine,
  .prismedia-media-engine :global(media-provider),
  .prismedia-media-engine :global(video),
  .prismedia-media-engine :global(media-poster) {
    outline: none;
  }

  .prismedia-player-surface:focus,
  .prismedia-player-surface:focus-visible,
  .prismedia-media-engine:focus,
  .prismedia-media-engine:focus-visible,
  .prismedia-media-engine :global(video:focus),
  .prismedia-media-engine :global(video:focus-visible),
  .prismedia-media-engine :global(media-poster:focus),
  .prismedia-media-engine :global(media-poster:focus-visible) {
    box-shadow: none;
    outline: none;
  }

  .prismedia-media-engine :global(media-provider) {
    display: block;
    height: 100%;
    inset: 0;
    position: absolute;
    width: 100%;
  }

  .prismedia-media-engine :global(video),
  .prismedia-media-engine :global(media-poster) {
    -webkit-tap-highlight-color: transparent;
    background: #000;
    border-radius: 0;
    height: 100%;
    inset: 0;
    object-fit: contain;
    position: absolute;
    width: 100%;
  }

  .prismedia-media-engine :global(video),
  .prismedia-media-engine :global(media-poster img) {
    filter: var(--picture-filter);
  }

  .prismedia-media-engine :global(media-poster img) {
    display: block;
    height: 100%;
    object-fit: cover;
    object-position: center;
    width: 100%;
  }

  :global(.prismedia-media-engine[data-started] media-poster),
  :global(.prismedia-media-engine[data-playing] media-poster) {
    opacity: 0;
    visibility: hidden;
  }

  :global(html:has(.prismedia-player-surface.fullscreen)) {
    overflow: hidden;
  }

  .prismedia-player-surface.fullscreen {
    padding: 0;
    margin: 0;
    color: var(--color-text-primary);
    --player-chrome-inline-padding: max(1rem, env(safe-area-inset-left), env(safe-area-inset-right));
    --player-chrome-bottom: max(0.75rem, env(safe-area-inset-bottom));
    container-type: size;
    border: 0;
    border-radius: 0;
    background: #000;
    display: flex;
    align-items: center;
    justify-content: center;
    height: 100dvh;
    inset: 0;
    position: fixed;
    width: 100vw;
  }

  .prismedia-player-surface.fullscreen .prismedia-media-engine {
    aspect-ratio: auto;
    height: 100%;
    max-width: none;
    position: relative;
    width: 100%;
  }

  /* Only the picture turns. The provider owns both poster and video, and the
     media engine retains its original dimensions, playhead and controls. */
  .editing .prismedia-media-engine :global(media-poster img),
  .prismedia-player-surface.fullscreen .prismedia-media-engine :global(media-poster img) {
    object-fit: contain;
  }

  .fullscreen .prismedia-media-engine :global(media-provider) {
    transform: translate(-50%, -50%) rotate(var(--picture-angle));
    inset: 50% auto auto 50%;
  }

  .fullscreen:is([data-rotation="90"], [data-rotation="270"]) .prismedia-media-engine :global(media-provider) {
    width: 100cqh;
    height: 100cqw;
  }
</style>
