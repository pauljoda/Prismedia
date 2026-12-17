/**
 * Cross-browser fullscreen helpers. Mobile Safari often ignores
 * `Element.requestFullscreen()` on wrapper divs. Use
 * the top layer to keep custom controls available on these devices.
 */

type FullscreenElement = Element & {
  webkitRequestFullscreen?: () => Promise<void> | void;
  mozRequestFullScreen?: () => Promise<void> | void;
  msRequestFullscreen?: () => Promise<void> | void;
};

type VideoWithWebKit = HTMLVideoElement & {
  webkitEnterFullscreen?: () => void;
};

function requestFullscreenOn(el: Element): Promise<void> {
  const anyEl = el as FullscreenElement;
  const result =
    el.requestFullscreen?.() ??
    (anyEl.webkitRequestFullscreen
      ? Promise.resolve(anyEl.webkitRequestFullscreen())
      : undefined) ??
    (anyEl.mozRequestFullScreen
      ? Promise.resolve(anyEl.mozRequestFullScreen())
      : undefined) ??
    (anyEl.msRequestFullscreen
      ? Promise.resolve(anyEl.msRequestFullscreen())
      : undefined);

  return result ?? Promise.reject(new Error("Fullscreen API not available"));
}

/** With a target, only match the element that owns the fullscreen controls. */
export function isDocumentFullscreen(target?: Element): boolean {
  if (typeof document === "undefined") return false;
  const doc = document as Document & { webkitFullscreenElement?: Element | null };
  const current = document.fullscreenElement ?? doc.webkitFullscreenElement;
  return target ? current === target : Boolean(current);
}

export function exitDocumentFullscreen(): void {
  if (typeof document === "undefined") return;
  const doc = document as Document & {
    webkitExitFullscreen?: () => Promise<void> | void;
    msExitFullscreen?: () => Promise<void> | void;
  };
  void (
    document.exitFullscreen?.() ??
    doc.webkitExitFullscreen?.() ??
    doc.msExitFullscreen?.()
  );
}

/** Keep the video in its existing DOM position and playback session. If wrapper
 * fullscreen is unavailable, use the top layer to fill the viewport, escaping
 * transformed ancestors. Older browsers retain the native video fallback. */
export async function enterMediaFullscreen(
  container: Element,
  video: HTMLVideoElement | null,
): Promise<boolean> {
  const videoWebKit = video as VideoWithWebKit | null;

  try {
    await requestFullscreenOn(container);
    return true;
  } catch {
    if (container instanceof HTMLElement && typeof container.showPopover === "function") {
      try {
        container.setAttribute("popover", "manual");
        container.showPopover();
        return true;
      } catch {
        container.removeAttribute("popover");
      }
    }
  }

  if (video) {
    try {
      await requestFullscreenOn(video);
      return true;
    } catch {
      /* fall through to WebKit native video fullscreen */
    }
  }

  try {
    if (videoWebKit?.webkitEnterFullscreen) {
      videoWebKit.webkitEnterFullscreen();
      return true;
    }
  } catch {
    /* noop — e.g. no loaded media */
  }

  return false;
}
