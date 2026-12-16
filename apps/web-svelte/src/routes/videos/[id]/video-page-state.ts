import type { ConsumptionState } from "$lib/entities/video-capabilities";
import type { LibrarySettings } from "$lib/api/settings";
import type {
  SubtitleAppearance,
  SubtitleDisplayStyle,
  SubtitlePreferenceTerm,
} from "$lib/player/subtitle-types";
import { defaultSubtitlePreferenceTerms } from "$lib/player/subtitle-types";

const transcriptDockedKey = "prismedia:transcript-docked";
const transcriptDockWidthKey = "prismedia:transcript-dock-width";

export interface VideoSubtitleDefaults {
  autoEnable: boolean;
  preferredTerms: SubtitlePreferenceTerm[];
  appearance: SubtitleAppearance;
}

export interface TranscriptDockPreferences {
  docked: boolean;
  videoPercent: number;
}

export function formatVideoTimestamp(seconds: number): string {
  const safeSeconds = Number.isFinite(seconds) ? Math.max(0, seconds) : 0;
  const hours = Math.floor(safeSeconds / 3600);
  const minutes = Math.floor((safeSeconds % 3600) / 60);
  const wholeSeconds = Math.floor(safeSeconds % 60);
  if (hours > 0) {
    return `${hours}:${String(minutes).padStart(2, "0")}:${String(wholeSeconds).padStart(2, "0")}`;
  }
  return `${minutes}:${String(wholeSeconds).padStart(2, "0")}`;
}

/** Summarizes watch history independently of the current playback position. */
export function formatViewingHistory(state: Pick<ConsumptionState, "accessCount" | "completionCount" | "activeSeconds"> | null): string | null {
  if (!state) return null;
  const { accessCount, completionCount, activeSeconds } = state;
  const parts: string[] = [];
  if (accessCount > 0) parts.push(accessCount === 1 ? "Opened once" : `Opened ${accessCount} times`);
  if (completionCount > 0) parts.push(`${completionCount} completed`);
  if (activeSeconds > 0) parts.push(`${formatVideoTimestamp(activeSeconds)} active`);
  return parts.length > 0 ? parts.join(" · ") : null;
}

export function buildSubtitleDefaults(
  settings: LibrarySettings | null,
): VideoSubtitleDefaults | undefined {
  if (!settings) return undefined;

  return {
    autoEnable: settings.subtitlesAutoEnable ?? false,
    preferredTerms: settings.subtitlesPreferredTerms ?? defaultSubtitlePreferenceTerms,
    appearance: {
      style: (settings.subtitleStyle ?? "stylized") as SubtitleDisplayStyle,
      fontScale: settings.subtitleFontScale ?? 1,
      positionPercent: settings.subtitlePositionPercent ?? 88,
      opacity: settings.subtitleOpacity ?? 1,
    },
  };
}

export function clampTranscriptDockPercent(value: number): number {
  return Math.max(40, Math.min(92, value));
}

export function readTranscriptDockPreferences(storage: Pick<Storage, "getItem">): TranscriptDockPreferences {
  const savedWidth = Number(storage.getItem(transcriptDockWidthKey));
  return {
    docked: storage.getItem(transcriptDockedKey) === "1",
    videoPercent: Number.isFinite(savedWidth) && savedWidth >= 40 && savedWidth <= 92
      ? savedWidth
      : 80,
  };
}

export function writeTranscriptDockPreference(storage: Pick<Storage, "setItem">, docked: boolean): void {
  storage.setItem(transcriptDockedKey, docked ? "1" : "0");
}

export function writeTranscriptDockWidth(storage: Pick<Storage, "setItem">, videoPercent: number): void {
  storage.setItem(transcriptDockWidthKey, String(Math.round(clampTranscriptDockPercent(videoPercent))));
}
