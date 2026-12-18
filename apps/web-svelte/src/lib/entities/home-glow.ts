import type { Attachment } from "svelte/attachments";
import { paletteFromImage } from "./artwork-palette";

type Source = "backdrop" | "cover" | "companion" | "shelf";
export type HomeGlow = (source: Source) => Attachment<HTMLElement>;

/** Project visible Continue artwork onto one backdrop outside the shelf's scroll clip. */
export function createHomeGlow() {
  const lights = new Map<HTMLElement, HTMLSpanElement>();
  let plane: HTMLElement;
  let visibility: IntersectionObserver;
  let resize: ResizeObserver;
  let frame = 0;

  function position() {
    frame = 0;
    const origin = plane.getBoundingClientRect();
    const placements = [];
    for (const [node, light] of lights) {
      if (Number(light.style.opacity) > 0) placements.push({ light, rect: node.getBoundingClientRect() });
    }
    for (const { light, rect } of placements) {
      light.style.left = `${rect.left - origin.left + rect.width / 2}px`;
      light.style.top = `${rect.top - origin.top + rect.height / 2}px`;
      light.style.setProperty("--art-width", `${rect.width}px`);
      light.style.setProperty("--art-height", `${rect.height}px`);
    }
  }

  function schedule() {
    if (!frame) frame = requestAnimationFrame(position);
  }

  function sample(node: HTMLElement, light: HTMLElement) {
    const image = node instanceof HTMLImageElement ? node : node.querySelector("img");
    const palette = image && paletteFromImage(image);
    light.style.setProperty("--primary", palette?.primary ?? "transparent");
    light.style.setProperty("--secondary", palette?.secondary ?? "transparent");
  }

  const mount: Attachment<HTMLElement> = node => {
    plane = node;
    resize = new ResizeObserver(schedule);
    resize.observe(plane);
    visibility = new IntersectionObserver(entries => {
      for (const entry of entries) {
        const source = entry.target as HTMLElement;
        const light = lights.get(source);
        if (!light) continue;
        if (entry.isIntersecting && !Number(light.style.opacity)) sample(source, light);
        light.style.opacity = String(entry.intersectionRatio);
      }
      schedule();
    }, { threshold: [0, .25, .5, .75, 1] });
    return () => {
      resize.disconnect();
      visibility.disconnect();
      cancelAnimationFrame(frame);
      frame = 0;
    };
  };

  const glow: HomeGlow = source => node => {
    const light = document.createElement("span");
    light.className = source;
    lights.set(node, light);
    plane.append(light);
    resize.observe(node);
    visibility.observe(node);
    const refresh = () => {
      if (Number(light.style.opacity) > 0) sample(node, light);
    };
    node.addEventListener("load", refresh, true);
    node.addEventListener("error", refresh, true);
    return () => {
      node.removeEventListener("load", refresh, true);
      node.removeEventListener("error", refresh, true);
      visibility.unobserve(node);
      resize.unobserve(node);
      light.remove();
      lights.delete(node);
    };
  };

  // Vertical page scroll moves sources and lights together. Only the horizontal
  // shelf needs new coordinates while scrolling.
  const shelf: Attachment<HTMLElement> = node => {
    node.addEventListener("scroll", schedule, true);
    return () => node.removeEventListener("scroll", schedule, true);
  };
  return { mount, glow, shelf };
}
