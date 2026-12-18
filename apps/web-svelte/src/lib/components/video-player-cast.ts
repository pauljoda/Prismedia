import type { MediaPlayerElement } from "vidstack/elements";
import { GOOGLE_CAST_SENDER_URL, type CastWindow } from "./video-player-types";

/** Manage Cast SDK loading and route device requests through the current Vidstack player. */
export function createVideoCasting(
  getPlayer: () => MediaPlayerElement | undefined,
  setNotice: (notice: string | null) => void,
) {
  let googleCastFrameworkPromise: Promise<boolean> | null = null;
  let googleCastFrameworkAvailable = false;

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
    const player = getPlayer();
    if (!player) return;
    const remote = (player as unknown as {
      remoteControl?: {
        requestAirPlay?: (trigger?: Event) => void;
        requestGoogleCast?: (trigger?: Event) => void;
      };
    }).remoteControl;
    if (!remote?.requestAirPlay && !remote?.requestGoogleCast) {
      setNotice("Casting is not available for this player.");
      return;
    }
    if ("WebKitPlaybackTargetAvailabilityEvent" in window) {
      if (remote.requestAirPlay) {
        setNotice(null);
        remote.requestAirPlay(event);
        return;
      }
      setNotice("AirPlay is not available for this player.");
      return;
    }

    if (!remote.requestGoogleCast) {
      setNotice("Google Cast is not available for this player.");
      return;
    }

    if (!(await loadGoogleCastFramework())) {
      setNotice("Google Cast is not available for this browser.");
      return;
    }
    try {
      remote.requestGoogleCast(event);
      setNotice(null);
      return;
    } catch (error) {
      console.error("ERROR MediaPlayer [vidstack] Google Cast request failed", error);
      setNotice("Google Cast is not available for this browser.");
    }
  }

  return { loadGoogleCastFramework, requestCast };
}
