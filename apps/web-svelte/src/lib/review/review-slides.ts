import type { Component } from "svelte";
import type { Paper } from "@prismedia/ui-svelte";
import { ACTIVITY_REVIEW_CARD_KIND, ACTIVITY_REVIEW_MEASURE, ACTIVITY_REVIEW_SPAN, type ActivityReviewCardKindCode, type ActivityReviewSpanCode } from "$lib/api/generated/codes";
import { entityPaper } from "$lib/entities/entity-paper";
import { formatDayKey } from "$lib/stats/consumption-stats";
import ArchetypeSlide from "$lib/components/review/slides/ArchetypeSlide.svelte";
import BusiestDaySlide from "$lib/components/review/slides/BusiestDaySlide.svelte";
import ComparisonSlide from "$lib/components/review/slides/ComparisonSlide.svelte";
import DiscoveriesSlide from "$lib/components/review/slides/DiscoveriesSlide.svelte";
import FavoriteSlide from "$lib/components/review/slides/FavoriteSlide.svelte";
import FinishedSlide from "$lib/components/review/slides/FinishedSlide.svelte";
import FirstSlide from "$lib/components/review/slides/FirstSlide.svelte";
import MarathonSlide from "$lib/components/review/slides/MarathonSlide.svelte";
import OnRepeatSlide from "$lib/components/review/slides/OnRepeatSlide.svelte";
import OpeningSlide from "$lib/components/review/slides/OpeningSlide.svelte";
import PeopleSlide from "$lib/components/review/slides/PeopleSlide.svelte";
import RankingSlide from "$lib/components/review/slides/RankingSlide.svelte";
import RevisitedSlide from "$lib/components/review/slides/RevisitedSlide.svelte";
import RhythmSlide from "$lib/components/review/slides/RhythmSlide.svelte";
import StreakSlide from "$lib/components/review/slides/StreakSlide.svelte";
import SummarySlide from "$lib/components/review/slides/SummarySlide.svelte";
import TagsSlide from "$lib/components/review/slides/TagsSlide.svelte";
import TimelineSlide from "$lib/components/review/slides/TimelineSlide.svelte";
import TotalSlide from "$lib/components/review/slides/TotalSlide.svelte";
import type { Review, ReviewCard, ReviewTitle } from "./review";
import type { ReviewPlayer } from "./review-player.svelte";
import { ARCHETYPES, clockHour, counted, inDays, kindNoun, listed, percent, spokenAmount, spokenDay, spokenRange, weekdayName } from "./review-words";

/** What every slide is given. */
export interface SlideProps<Kind extends ActivityReviewCardKindCode = ActivityReviewCardKindCode> {
  card: ReviewCard<Kind>;
  review: Review;
  player: ReviewPlayer;
  /** Place in the story, which decides whose turn it is to lend its paper. */
  turn: number;
}

/** The paper a slide is told on. */
export interface ReviewLook {
  /** One kind's paper, or null for all of the period's kinds side by side. */
  paper: Paper | null;
  /** Dark ink on a bright title sheet instead of cream on a deep one. */
  bright?: boolean;
  /** The rays open sooner, for a slide with little to say. */
  open?: boolean;
}

/** One slide, ready to be shown. */
export interface ReviewSlide {
  card: ReviewCard;
  component: Component<SlideProps>;
  look: ReviewLook;
  seconds: number;
  /** The whole slide in words, for anyone who cannot see it. */
  spoken: string;
}

interface SlideDefinition<Kind extends ActivityReviewCardKindCode> {
  component: Component<SlideProps<Kind>>;
  /** Time to read it, when the story turns its own pages. */
  seconds: number;
  look: (card: ReviewCard<Kind>, review: Review, turn: number) => ReviewLook;
  say: (card: ReviewCard<Kind>, review: Review) => string;
}

const turning = (_card: unknown, review: Review, turn: number): ReviewLook => ({ paper: review.turnPaper(turn) });
const brightTurning = (_card: unknown, review: Review, turn: number): ReviewLook => ({ paper: review.turnPaper(turn), bright: true });
const everyPaper = (): ReviewLook => ({ paper: null });
const titlePaper = (card: { titleId: string }, review: Review): ReviewLook => ({ paper: review.title(card.titleId).paper });

/** How each kind of card is told. A new kind of card needs its slide here and nothing else. */
const SLIDES: { [Kind in ActivityReviewCardKindCode]: SlideDefinition<Kind> } = {
  [ACTIVITY_REVIEW_CARD_KIND.opening]: {
    component: OpeningSlide, seconds: 5, look: () => ({ paper: null, open: true }),
    say: (card, review) => `${review.label}. ${counted(card.titleCount, "title")}: ${listed(card.kinds.map((kind) => kindNoun(kind, 2)))}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.first]: {
    component: FirstSlide, seconds: 6, look: titlePaper,
    say: (card, review) => `First up, ${spokenDay(card.at.slice(0, 10), review.spansYears)}: ${[review.title(card.titleId).name, card.part].filter(Boolean).join(", ")}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.total]: {
    component: TotalSlide, seconds: 7, look: brightTurning,
    say: (card, review) => {
      const days = inDays(card.activeSeconds);
      return `${review.measure.say(totalAmount(card, review))}${days ? `, which is ${days}` : ""}. ${counted(card.titleCount, "title")} on ${counted(card.activeDays, "day")}.`;
    },
  },
  [ACTIVITY_REVIEW_CARD_KIND.timeline]: {
    component: TimelineSlide, seconds: 9, look: turning,
    say: (card, review) => `${stepName(card.span, card.steps[card.peakIndex])} was your busiest ${card.span}, with ${spokenAmount(review.measureCode, card.steps[card.peakIndex].amount)}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.favorite]: {
    component: FavoriteSlide, seconds: 8, look: turning,
    // The answer is only spoken once it is on the slide.
    say: (card, review) => card.choices.length
      ? `Which one ${review.measure.most}? ${listed(card.choices.map((id) => review.title(id).name))}.`
      : sayFavorite(card, review),
  },
  [ACTIVITY_REVIEW_CARD_KIND.ranking]: {
    component: RankingSlide, seconds: 8, look: (card) => ({ paper: entityPaper(card.entityKind) }),
    say: (card, review) => `Top ${kindNoun(card.entityKind, 2)}: ${card.entries.map((entry, index) => `${index + 1}, ${review.title(entry.titleId).name}, ${spokenAmount(card.measure, entry.amount, card.entityKind)}`).join("; ")}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.marathon]: {
    component: MarathonSlide, seconds: 7, look: (card, review) => ({ ...titlePaper(card, review), bright: true }),
    say: (card, review) => `${card.partCount} ${kindNoun(card.partKind, card.partCount)} of ${review.title(card.titleId).name} in one day, ${spokenDay(card.day, review.spansYears)}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.onRepeat]: {
    component: OnRepeatSlide, seconds: 7, look: titlePaper,
    say: (card, review) => `${review.title(card.titleId).name} played ${counted(card.playCount, "time")} in one day, ${spokenDay(card.day, review.spansYears)}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.people]: {
    component: PeopleSlide, seconds: 7, look: (card, review) => ({ paper: review.title(card.people[0].titleId).paper, bright: true }),
    say: (card, review) => `Most often in the cast: ${listed(card.people.map((person) => `${review.title(person.titleId).name} in ${counted(person.titleCount, "title")}`))}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.tags]: {
    component: TagsSlide, seconds: 7, look: (card, review) => ({ paper: review.title(card.tags[0].titleId).paper }),
    say: (card, review) => `Your titles had these in common: ${listed(card.tags.map((tag) => `${review.title(tag.titleId).name} on ${tag.titleCount}`))}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.finished]: {
    component: FinishedSlide, seconds: 7, look: everyPaper,
    say: (card) => `${card.count} finished: ${listed(card.kinds.map((kind) => counted(kind.count, kindNoun(kind.kind, 1), kindNoun(kind.kind, 2))))}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.revisited]: {
    component: RevisitedSlide, seconds: 7, look: (card, review) => ({ paper: review.title(card.entries[0].titleId).paper }),
    say: (card, review) => `Finished more than once: ${listed(card.entries.map((entry) => `${review.title(entry.titleId).name} on ${counted(entry.finishedDays, "day")}`))}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.streak]: {
    component: StreakSlide, seconds: 7, look: brightTurning,
    say: (card) => `${card.length} days in a row, ${spokenRange(card.firstDay, card.lastDay)}. Active on ${counted(card.activeDays, "day")} altogether.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.busiestDay]: {
    component: BusiestDaySlide, seconds: 7, look: turning,
    say: (card, review) => `Your fullest day was ${spokenDay(card.day, review.spansYears)}, with ${spokenAmount(review.measureCode, card.amount)}. A usual active day had ${spokenAmount(review.measureCode, card.typicalAmount)}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.rhythm]: {
    component: RhythmSlide, seconds: 8, look: turning,
    say: (card) => `You most often started something around ${clockHour(card.peakHour)}. ${weekdayName(card.peakWeekday)} was your fullest day of the week.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.discoveries]: {
    component: DiscoveriesSlide, seconds: 7, look: brightTurning,
    say: (card, review) => `${card.newCount} of ${counted(card.titleCount, "title")} were new to you here, including ${listed(card.titleIds.map((id) => review.title(id).name))}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.comparison]: {
    component: ComparisonSlide, seconds: 7, look: turning,
    say: (card, review) => `${spokenAmount(review.measureCode, card.amount)}, against ${spokenAmount(review.measureCode, card.previousAmount)} for ${spokenRange(card.previousFirstDay, card.previousLastDay)}.`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.archetype]: {
    component: ArchetypeSlide, seconds: 7, look: brightTurning,
    say: (card, review) => `${ARCHETYPES[card.archetype].name}. ${ARCHETYPES[card.archetype].fact(percent(card.share), card.titleId ? review.title(card.titleId).name : undefined)}`,
  },
  [ACTIVITY_REVIEW_CARD_KIND.summary]: {
    component: SummarySlide, seconds: 10, look: everyPaper,
    say: (card, review) => `${review.label} in one picture: ${spokenAmount(review.measureCode, card.amount)}, ${counted(card.titleCount, "title")}, ${counted(card.activeDays, "active day")}, longest streak ${counted(card.longestStreak, "day")}.`,
  },
};

/** Every slide of a review, in the order the server put its cards. */
export function tellReview(review: Review): ReviewSlide[] {
  return review.cards.map((card, turn) => {
    // The table is exhaustive by kind; TypeScript cannot follow one kind through all three uses.
    const definition = SLIDES[card.kind] as unknown as SlideDefinition<ActivityReviewCardKindCode>;
    return {
      card,
      component: definition.component as Component<SlideProps>,
      look: definition.look(card, review, turn),
      seconds: definition.seconds,
      spoken: definition.say(card, review),
    };
  });
}

export function sayFavorite(card: ReviewCard<"favorite">, review: Review): string {
  return `${review.title(card.entry.titleId).name}: ${spokenAmount(review.measureCode, card.entry.amount)}, ${percent(card.share)} ${review.measure.share}.`;
}

/** The period's total in the review's own measure. */
export function totalAmount(card: ReviewCard<"total">, review: Review): number {
  return {
    [ACTIVITY_REVIEW_MEASURE.time]: card.activeSeconds,
    [ACTIVITY_REVIEW_MEASURE.opened]: card.openedCount,
    [ACTIVITY_REVIEW_MEASURE.completed]: card.completedCount,
    [ACTIVITY_REVIEW_MEASURE.skipped]: card.skippedCount,
  }[review.measureCode];
}

/** How far some covers spread: the side of the square they would fill at a height of 1. */
export function spread(titles: readonly ReviewTitle[]): number {
  return Math.sqrt(titles.reduce((width, title) => width + title.aspect, 0));
}

/** A timeline step's name in a sentence. */
export function stepName(span: ActivityReviewSpanCode, step: { firstDay: string; lastDay: string }): string {
  if (span === ACTIVITY_REVIEW_SPAN.year) return step.firstDay.slice(0, 4);
  if (span === ACTIVITY_REVIEW_SPAN.month) return formatDayKey(step.firstDay, { month: "long" });
  if (span === ACTIVITY_REVIEW_SPAN.week) return `The week of ${formatDayKey(step.firstDay, { month: "long", day: "numeric" })}`;
  return spokenDay(step.firstDay);
}

/** The most days the streak's calendar can show and still be read. */
const MOST_DAYS = 380;

/** Every day from the first active one to the last, ending with the run when there are too many to show. */
export function daysAround(card: ReviewCard<"streak">): { day: string; active: boolean; inRun: boolean }[] {
  const active = new Set(card.days.map((day) => day.day));
  const at = (day: string) => Date.parse(`${day}T00:00:00Z`) / 86_400_000;
  const [first, last] = [at(card.days[0].day), at(card.days[card.days.length - 1].day)];
  const end = last - first < MOST_DAYS ? last : Math.min(last, Math.max(at(card.lastDay), first + MOST_DAYS - 1));
  const start = Math.max(first, end - MOST_DAYS + 1);
  return Array.from({ length: end - start + 1 }, (_, index) => {
    const day = new Date((start + index) * 86_400_000).toISOString().slice(0, 10);
    return { day, active: active.has(day), inRun: day >= card.firstDay && day <= card.lastDay };
  });
}
