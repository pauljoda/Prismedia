/** Durations in milliseconds, matching the `--duration-*` tokens. */
export const dur = {
  press: 70,
  fast: 140,
  normal: 180,
  moderate: 260,
  slow: 320,
} as const;

/** Curves matching the `--ease-*` tokens, for the Web Animations API. */
export const ease = {
  default: "cubic-bezier(0.2, 0, 0, 1)",
  enter: "cubic-bezier(0.16, 1, 0.3, 1)",
  exit: "cubic-bezier(0.4, 0, 1, 1)",
} as const;

/** Honors the person's system preference for reduced motion. */
export function prefersReducedMotion(): boolean {
  if (typeof window === "undefined" || !window.matchMedia) return false;
  return window.matchMedia("(prefers-reduced-motion: reduce)").matches;
}
