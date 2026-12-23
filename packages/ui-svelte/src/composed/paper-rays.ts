/** One sheet's edge in a stack that opens across a whole surface. */
export interface PaperRay {
  /** Where the edge meets the bottom: 0 at the first edge, 1 at the last. */
  foot: number;
  /** Horizontal travel for each unit of height. */
  slope: number;
  /** How much of the bright paper shows: 1 for the first sheet, 0 for the kind's deepest paper. */
  brightness: number;
}

/** Lean of the first and last edge, in degrees off vertical. The first is the mark's own steepest ray. */
const LEAN = { first: 18.1, last: 52 };

/**
 * Edges for `count` sheets, turning in equal steps while their feet spread along the bottom. They share
 * no single point, so the stack fills its surface instead of pinching into a beam.
 */
export function paperRays(count: number): PaperRay[] {
  return Array.from({ length: count }, (_, index) => {
    const turn = count > 1 ? index / (count - 1) : 0;
    return {
      foot: turn,
      slope: Math.tan(((LEAN.first + (LEAN.last - LEAN.first) * turn) * Math.PI) / 180),
      brightness: (1 - turn) ** 1.3,
    };
  });
}

/** A kind's paper at one brightness, from its deep sheet through mid to bright. */
export function paperTone(brightness: number): string {
  const mid = brightness < 0.5;
  const share = Math.round((mid ? brightness * 2 : brightness * 2 - 1) * 100);
  return mid
    ? `color-mix(in srgb, var(--entity-mid) ${share}%, var(--entity-deep))`
    : `color-mix(in srgb, var(--entity-accent) ${share}%, var(--entity-mid))`;
}
