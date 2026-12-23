import { Paper, paperRays } from "@prismedia/ui-svelte";
import { PrismMark } from "$lib/components/prism-mark";
import grain from "../../styles/grain.webp";
import type { Review, ReviewCard, ReviewTitle } from "./review";
import { ARCHETYPES, kindNoun } from "./review-words";

const WIDTH = 1080;
const HEIGHT = 1920;
const MARGIN = 76;
const INK = "#f7f2e7";
const QUIET = "#cfcac0";
const HEADING = '"Geologica Variable", "Avenir Next", sans-serif';
const BODY = '"Hanken Grotesk Variable", "Helvetica Neue", sans-serif';

/**
 * The closing picture, drawn in this browser at the size phones share. Nothing leaves the device: the covers
 * are the ones already on the page, and the finished picture goes only where the viewer puts it.
 */
export class ReviewPoster {
  // #region Variables

  private readonly context: CanvasRenderingContext2D;

  // #endregion

  // #region Constructors

  constructor(
    private readonly canvas: HTMLCanvasElement,
    private readonly review: Review,
    private readonly card: ReviewCard<"summary">,
  ) {
    canvas.width = WIDTH;
    canvas.height = HEIGHT;
    this.context = canvas.getContext("2d")!;
  }

  // #endregion

  // #region Actions - Drawing

  /** Draws the whole picture. Covers that cannot be loaded are replaced by their kind's paper. */
  public async draw(): Promise<void> {
    const leaders = this.card.leaders.map((id) => this.review.title(id));
    const [texture, ...covers] = await Promise.all([
      loadImage(grain),
      ...leaders.map((title) => loadImage(title.large)),
      document.fonts?.load(`700 80px ${HEADING}`).then(() => null),
      document.fonts?.load(`500 40px ${BODY}`).then(() => null),
    ]);
    this.drawSheets();
    this.drawWords();
    leaders.forEach((title, index) => this.drawLeader(title, covers[index] ?? null, index, leaders.length));
    this.drawFoot();
    if (texture) {
      this.context.fillStyle = this.context.createPattern(texture, "repeat")!;
      this.context.fillRect(0, 0, WIDTH, HEIGHT);
    }
  }

  /** The finished picture as a PNG file. */
  public async file(): Promise<File> {
    const blob = await new Promise<Blob | null>((resolve) => this.canvas.toBlob(resolve, "image/png"));
    if (!blob) throw new Error("The picture could not be made.");
    return new File([blob], `prismedia-review-${this.review.label.replace(/[^\p{L}\p{N}]+/gu, "-").toLowerCase()}.png`, { type: "image/png" });
  }

  private drawSheets(): void {
    const { context } = this;
    const papers = [...new Set([...this.review.papers, Paper.coral, Paper.butter, Paper.green, Paper.sky, Paper.violet])].slice(0, 5);
    const rays = paperRays(papers.length);
    context.fillStyle = papers[papers.length - 1].bright;
    context.fillRect(0, 0, WIDTH, HEIGHT);
    [...rays.keys()].reverse().forEach((index) => {
      const foot = WIDTH * (0.46 + 0.62 * rays[index].foot);
      context.save();
      context.shadowColor = "rgb(0 0 0 / 0.45)";
      context.shadowBlur = 34;
      context.shadowOffsetX = 8;
      context.fillStyle = index === 0 ? "#19191c" : papers[index - 1].bright;
      context.beginPath();
      context.moveTo(-60, -60);
      context.lineTo(foot + rays[index].slope * (HEIGHT + 60), -60);
      context.lineTo(foot - rays[index].slope * 60, HEIGHT + 60);
      context.lineTo(-60, HEIGHT + 60);
      context.fill();
      context.restore();
    });
  }

  private drawWords(): void {
    const { card, review } = this;
    const amount = review.measure.figure(card.amount);
    const label = review.label.replaceAll("\u00a0", " ");
    const labelSize = this.fit(label, 760, 300, WIDTH - MARGIN * 2, 48);
    this.text(label, MARGIN - labelSize * 0.05, 120 + labelSize * 0.74, INK);

    const figures: [string, string][] = [
      [amount.value.toLocaleString(), amount.unit],
      [card.titleCount.toLocaleString(), card.titleCount === 1 ? "title" : "titles"],
      [card.activeDays.toLocaleString(), card.activeDays === 1 ? "active day" : "active days"],
      [card.longestStreak.toLocaleString(), card.longestStreak === 1 ? "day streak" : "days in a row"],
    ];
    const top = 190 + labelSize * 0.74;
    const [valueFont, unitFont] = [`720 74px ${HEADING}`, `500 32px ${BODY}`];
    const widths = figures.map(([value, unit]) => Math.max(this.width(value, valueFont), this.width(unit, unitFont)));
    // Even gaps between the figures themselves, so a long total keeps clear of the next one.
    const gap = Math.min(110, (WIDTH - MARGIN * 2.6 - widths.reduce((sum, width) => sum + width, 0)) / 3);
    let x = MARGIN;
    figures.forEach(([value, unit], index) => {
      this.context.font = valueFont;
      this.text(value, x, top + 74, INK);
      this.context.font = unitFont;
      this.text(unit, x, top + 122, QUIET);
      x += widths[index] + gap;
    });
  }

  /** Up to six leaders in rows of three, each cover whole and standing on its caption. */
  private drawLeader(title: ReviewTitle, cover: HTMLImageElement | null, index: number, count: number): void {
    const { context } = this;
    const columns = count <= 2 ? count : count === 4 ? 2 : 3;
    const rows = Math.ceil(count / columns);
    const gap = 36;
    const [areaTop, areaHeight] = [596, 1096];
    const cell = { width: (WIDTH - MARGIN * 2 - gap * (columns - 1)) / columns, height: areaHeight / rows };
    const caption = 104;
    const width = Math.min(cell.width, (cell.height - caption - 40) * title.aspect);
    const height = width / title.aspect;
    const x = MARGIN + (index % columns) * (cell.width + gap);
    const base = areaTop + (Math.floor(index / columns) + 1) * cell.height - 28;

    // Caption and cover share one dark sheet, so the words never lie on a bright ray.
    const sheetTop = base - caption - height;
    context.save();
    context.shadowColor = "rgb(0 0 0 / 0.5)";
    context.shadowBlur = 30;
    context.shadowOffsetY = 12;
    context.fillStyle = "#19191c";
    this.box(x, sheetTop, cell.width, height + caption, 16);
    context.fill();
    context.restore();

    context.save();
    this.box(x + (cell.width - width) / 2, sheetTop, width, height, 16);
    context.clip();
    context.fillStyle = title.paper.mid;
    context.fillRect(x, sheetTop, cell.width, height);
    if (cover) {
      const scale = Math.max(width / cover.naturalWidth, height / cover.naturalHeight);
      const [w, h] = [cover.naturalWidth * scale, cover.naturalHeight * scale];
      context.drawImage(cover, x + (cell.width - w) / 2, sheetTop + (height - h) / 2, w, h);
    }
    context.restore();

    context.font = `600 26px ${BODY}`;
    this.text(`Top ${kindNoun(title.kind, 1)}`, x + 18, sheetTop + height + 40, title.paper.bright);
    context.font = `650 32px ${HEADING}`;
    this.text(this.clip(title.name, cell.width - 36), x + 18, sheetTop + height + 80, INK);
  }

  private drawFoot(): void {
    const { context, card } = this;
    context.save();
    context.shadowColor = "rgb(0 0 0 / 0.5)";
    context.shadowBlur = 30;
    context.fillStyle = "#121214";
    context.fillRect(0, HEIGHT - 176, WIDTH, 176);
    context.restore();

    const size = 84;
    const [left, top, width] = PrismMark.viewBox.split(" ").map(Number);
    context.save();
    context.translate(MARGIN, HEIGHT - 130);
    context.scale(size / width, size / width);
    context.translate(-left, -top);
    context.clip(new Path2D(PrismMark.outline));
    for (const sheet of PrismMark.at(size).sheets(false)) {
      context.fillStyle = sheet.color;
      context.fill(new Path2D(sheet.path));
    }
    context.restore();
    context.font = `700 44px ${HEADING}`;
    this.text("Prismedia", MARGIN + size + 24, HEIGHT - 74, INK);
    if (card.archetype) {
      const name = ARCHETYPES[card.archetype].name;
      this.text(name, WIDTH - MARGIN - context.measureText(name).width, HEIGHT - 74, INK);
    }
  }

  // #endregion

  // #region Actions - Text

  private text(words: string, x: number, y: number, color: string): void {
    this.context.fillStyle = color;
    this.context.fillText(words, x, y);
  }

  private width(words: string, font: string): number {
    this.context.font = font;
    return this.context.measureText(words).width;
  }

  /** Sets the largest heading size at which a line fits, and returns it. */
  private fit(words: string, weight: number, largest: number, width: number, smallest: number): number {
    this.context.letterSpacing = "-0.05em";
    let size = largest;
    do this.context.font = `${weight} ${size}px ${HEADING}`;
    while (this.context.measureText(words).width > width && (size -= 4) > smallest);
    return size;
  }

  private clip(words: string, width: number): string {
    this.context.letterSpacing = "-0.02em";
    if (this.context.measureText(words).width <= width) return words;
    let end = words.length;
    while (end > 1 && this.context.measureText(`${words.slice(0, end).trimEnd()}…`).width > width) end -= 1;
    return `${words.slice(0, end).trimEnd()}…`;
  }

  private box(x: number, y: number, width: number, height: number, radius: number): void {
    this.context.beginPath();
    this.context.roundRect(x, y, width, height, radius);
  }

  // #endregion
}

function loadImage(src: string | null): Promise<HTMLImageElement | null> {
  if (!src) return Promise.resolve(null);
  return new Promise((resolve) => {
    const image = new Image();
    image.onload = () => resolve(image);
    image.onerror = () => resolve(null);
    image.src = src;
  });
}
