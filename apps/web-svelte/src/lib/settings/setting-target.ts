import { page } from "$app/state";
import { tick } from "svelte";

/** Reveal a directory result once its editor mounts, even for asynchronously loaded sections. */
export function settingTarget(key: string) {
  return (node: HTMLElement) => {
    if (page.url.searchParams.get("setting") !== key) return;
    node.dataset.settingTarget = "";
    node.tabIndex = -1;
    void tick().then(() => {
      if (node.isConnected && node.hasAttribute("data-setting-target")) {
        node.focus({ preventScroll: true });
        node.scrollIntoView?.({ block: "center" });
      }
    });
    return () => {
      delete node.dataset.settingTarget;
      node.removeAttribute("tabindex");
    };
  };
}
