import type { Paper } from "@prismedia/ui-svelte";
import type { Plain, ReviewResponse } from "$lib/api/activity-review";
import type { ActivityReviewCard, ActivityReviewTitle } from "$lib/api/generated/model";
import { ACTIVITY_REVIEW_CARD_KIND, type ActivityReviewCardKindCode, type ActivityReviewMeasureCode } from "$lib/api/generated/codes";
import { entityPaper } from "$lib/entities/entity-paper";
import { aspectRatioForKind, toAspectRatioNumeric, type EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
import { ReviewMeasure, spokenRange } from "./review-words";

/** One card of a review, by its kind. */
export type ReviewCard<Kind extends ActivityReviewCardKindCode = ActivityReviewCardKindCode> = Plain<Extract<ActivityReviewCard, { kind: Kind }>>;

/** Something a review names, with the artwork the library already prepared for it. */
export class ReviewTitle {
  // #region Variables

  public readonly id: string;
  public readonly kind: string;
  public readonly name: string;
  public readonly creator: string | null;
  /** Width over height of the kind's own frame. */
  public readonly aspect: number;
  public readonly paper: Paper;
  /** Artwork about 480 pixels wide. */
  public readonly small: string | null;
  /** Artwork about 960 pixels wide. */
  public readonly large: string | null;

  // #endregion

  // #region Constructors

  constructor(title: ActivityReviewTitle, card?: EntityThumbnailCard) {
    this.id = title.id;
    this.kind = title.kind;
    this.name = title.title;
    this.creator = title.creator;
    this.aspect = toAspectRatioNumeric(aspectRatioForKind(title.kind));
    this.paper = entityPaper(title.kind);
    // Archived titles have no card any more, and songs borrow their album's cover.
    this.small = card?.cover?.thumbSrc ?? card?.cover?.src ?? title.coverUrl;
    this.large = card?.cover?.thumbSrc2x ?? this.small;
  }

  // #endregion
}

/** A review ready to be told: its cards in order, and everything they name. */
export class Review {
  // #region Variables

  public readonly cards: readonly ReviewCard[];
  public readonly measureCode: ActivityReviewMeasureCode;
  public readonly measure: ReviewMeasure;
  /** The year, or the range of days. */
  public readonly label: string;
  public readonly isYear: boolean;
  /** Whether a single day has to be said with its year. */
  public readonly spansYears: boolean;
  /** Papers of the kinds in the period, most active first. */
  public readonly papers: readonly Paper[];

  private readonly titles: ReadonlyMap<string, ReviewTitle>;

  // #endregion

  // #region Constructors

  constructor(response: ReviewResponse, thumbnails: ReadonlyMap<string, EntityThumbnailCard> = new Map()) {
    this.cards = response.cards;
    this.measureCode = response.measure;
    this.measure = ReviewMeasure.of(response.measure);
    this.isYear = response.year !== null;
    this.label = response.year === null ? spokenRange(response.firstDay, response.lastDay) : String(response.year);
    this.spansYears = response.firstDay.slice(0, 4) !== response.lastDay.slice(0, 4);
    this.titles = new Map(response.titles.map((title) => [title.id, new ReviewTitle(title, thumbnails.get(title.id))]));
    this.papers = [...new Set((this.find(ACTIVITY_REVIEW_CARD_KIND.opening)?.kinds ?? []).map(entityPaper))];
  }

  // #endregion

  // #region Actions - Lookup

  /** The first card of a kind, when the review has one. */
  public find<Kind extends ActivityReviewCardKindCode>(kind: Kind): ReviewCard<Kind> | undefined {
    // TypeScript cannot narrow a union by a generic discriminator.
    return this.cards.find((card) => card.kind === kind) as unknown as ReviewCard<Kind> | undefined;
  }

  /** Something a card names. The server sends every one of them. */
  public title(id: string): ReviewTitle {
    const title = this.titles.get(id);
    if (!title) throw new Error(`The review does not name ${id}.`);
    return title;
  }

  /** The paper for a card about no single kind: the period's own kinds take turns. */
  public turnPaper(turn: number): Paper {
    return this.papers[turn % this.papers.length];
  }

  // #endregion
}
