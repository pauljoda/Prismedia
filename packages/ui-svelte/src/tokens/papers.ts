/**
 * One sheet of coloured paper. Each kind of media owns exactly one, so its colour names it everywhere.
 * The three tones are the same hue at three depths: bright is the sheet itself, mid and deep are the
 * sheets stacked behind it. `styles/tokens.css` carries the same values for stylesheets.
 */
export class Paper {
  // #region Static Variables

  public static readonly coral = new Paper("coral", "#e76556", "#814941", "#512e29");
  public static readonly amber = new Paper("amber", "#eb8f52", "#7d4e2f", "#4e311f");
  public static readonly butter = new Paper("butter", "#f4c358", "#6f5721", "#44371d");
  public static readonly moss = new Paper("moss", "#bdc66c", "#5a6028", "#393c20");
  public static readonly green = new Paper("green", "#7ac085", "#3a6741", "#26412a");
  public static readonly teal = new Paper("teal", "#5abdb0", "#126960", "#11423c");
  public static readonly sky = new Paper("sky", "#56aed9", "#24627f", "#193e50");
  public static readonly blue = new Paper("blue", "#5f8dd9", "#415b87", "#293954");
  public static readonly periwinkle = new Paper("periwinkle", "#8d84d6", "#595384", "#383553");
  public static readonly violet = new Paper("violet", "#b27ccd", "#6b4d79", "#43314c");
  public static readonly pink = new Paper("pink", "#da7eb9", "#794967", "#4c2e41");
  public static readonly rose = new Paper("rose", "#e3738b", "#804752", "#502d34");
  public static readonly peach = new Paper("peach", "#e9a397", "#814940", "#512f29");

  /** Every paper in the order light leaves the prism, warm end first. */
  public static readonly all: readonly Paper[] = [
    Paper.coral, Paper.amber, Paper.butter, Paper.moss, Paper.green, Paper.teal, Paper.sky,
    Paper.blue, Paper.periwinkle, Paper.violet, Paper.pink, Paper.rose, Paper.peach,
  ];

  // #endregion

  // #region Constructors

  private constructor(
    public readonly name: string,
    public readonly bright: string,
    public readonly mid: string,
    public readonly deep: string,
  ) {}

  // #endregion

  // #region Variables

  /** Inline style that hands this paper to every descendant that draws in the kind's colour. */
  public get style(): string {
    return `--entity-accent:${this.bright};--entity-mid:${this.mid};--entity-deep:${this.deep};`;
  }

  /** Position from the warm end of the spectrum. */
  public get order(): number {
    return Paper.all.indexOf(this);
  }

  // #endregion

  // #region Actions - Lookup

  /** The paper with this stored name. */
  public static named(name: string): Paper | undefined {
    return Paper.all.find((paper) => paper.name === name);
  }

  // #endregion
}
