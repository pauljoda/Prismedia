import { findFrameAtTime, loadTrickplayFrames, type TrickplayFrame } from "@prismedia/ui-svelte";
import { TextTrack, type VTTCueInit } from "vidstack";
import type { MediaPlayerElement } from "vidstack/elements";
import { buildTimelineChapterCues, findTimelineChapterTitle } from "$lib/player/timeline-chapters";
import { MARKER_CHAPTERS_TRACK_ID, type VideoPlayerMarker } from "./video-player-types";
import type { VideoTimelineHover } from "./VideoTimeline.svelte";

interface TimelineInputs {
  readonly player: MediaPlayerElement | undefined;
  readonly duration: number;
  readonly markers: readonly VideoPlayerMarker[];
  readonly playlist: string | undefined;
}

/** Keep seek previews and the player's chapter track in sync as sources change. */
export function createVideoTimeline(input: TimelineInputs) {
  let markerChaptersTrack: TextTrack | null = null;
  let timelineHover = $state<VideoTimelineHover | null>(null);
  let timelineTrickplayFrames = $state<TrickplayFrame[] | null>(null);
  let timelineTrickplayError = $state(false);
  const markerChapterCues = $derived(buildTimelineChapterCues(input.markers, input.duration));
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

  function updateTimelineHover(clientX: number, rect: DOMRect) {
    const duration = input.duration;
    if (duration <= 0) {
      timelineHover = null;
      return;
    }
    const percent = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width));
    const time = percent * duration;
    const windowSec = Math.max(duration * 0.01, 1.5);
    const markerTitles = input.markers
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
    const player = input.player;
    if (!player?.textTracks) return;
    setMarkerChapterTrack(player, markerChapterCues);
  }

  $effect(() => {
    const el = input.player;
    const cues = markerChapterCues;
    if (!el?.textTracks) return;

    setMarkerChapterTrack(el, cues);
    return () => removeMarkerChapterTrack(el);
  });

  $effect(() => {
    const playlist = input.playlist;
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

  return {
    get hover() { return timelineHover; },
    get previewFrame() { return timelinePreviewFrame; },
    get spriteDims() { return timelinePreviewSpriteDims; },
    clearHover() { timelineHover = null; },
    updateTimelineHover,
    syncMarkerChapterTrack,
  };
}
