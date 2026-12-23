import { Paper } from "@prismedia/ui-svelte";

/** One visible slice of the mark: the paper it is cut from and the sheet's outline, back to front. */
export interface PrismSheet {
  color: string;
  path: string;
}

/**
 * The Prismedia mark: an equilateral prism on its side, fanned from a point outside its lower-left
 * corner into slices of equal area. Small sizes drop slices so every colour stays readable.
 */
export class PrismMark {
  // #region Static Variables

  /** The rounded prism every sheet is trimmed to. */
  public static readonly outline =
    "M22.4 17.3A6.5 6.5 0 0 1 32.1 11.6L88.9 44.4A6.5 6.5 0 0 1 88.9 55.6L32.1 88.4A6.5 6.5 0 0 1 22.4 82.7Z";
  public static readonly viewBox = "21.4 10 80 80";

  private static readonly pivot = { x: 10.4, y: 113 } as const;

  /** Ray angles that give equal shares, with the papers they reveal from front to back. */
  private static readonly full = new PrismMark(
    [-1.2542, -1.1065, -0.9599, -0.8151],
    [Paper.coral, Paper.butter, Paper.green, Paper.sky, Paper.violet],
  );
  private static readonly small = new PrismMark(
    [-1.2169, -1.0332, -0.8514],
    [Paper.coral, Paper.butter, Paper.green, Paper.sky],
  );
  private static readonly tiny = new PrismMark([-1.1557, -0.9116], [Paper.coral, Paper.butter, Paper.sky]);

  // #endregion

  // #region Variables

  private readonly angles: readonly number[];
  private readonly papers: readonly Paper[];

  // #endregion

  // #region Constructors

  private constructor(angles: readonly number[], papers: readonly Paper[]) {
    this.angles = angles;
    this.papers = papers;
  }

  // #endregion

  // #region Actions - Drawing

  /** The cut of the mark that reads best at a size in pixels. */
  public static at(size: number): PrismMark {
    if (size <= 18) return PrismMark.tiny;
    return size <= 28 ? PrismMark.small : PrismMark.full;
  }

  /** The sheets from the back of the stack to the front, in their own papers or shades of one warm stack. */
  public sheets(warm = false): PrismSheet[] {
    const warmTones = [Paper.coral.bright, Paper.rose.bright, Paper.coral.mid, Paper.rose.mid, Paper.coral.deep];
    return this.papers
      .map((paper, index) => ({
        color: warm ? warmTones[index] : paper.bright,
        path: index === this.angles.length ? PrismMark.outline : PrismMark.slice(this.angles[index]),
      }))
      .reverse();
  }

  /** Everything to the left of a ray that leaves the pivot at an angle. */
  private static slice(angle: number): string {
    const { x, y } = PrismMark.pivot;
    const reach = 260;
    return `M${x} ${y}L-85 -129L${(x + reach * Math.cos(angle)).toFixed(1)} ${(y + reach * Math.sin(angle)).toFixed(1)}Z`;
  }

  // #endregion
}
