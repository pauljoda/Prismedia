import { CONSUMPTION_EVENT_KIND, type ConsumptionEventKindCode } from "$lib/api/generated/codes";
import { isEntityKindCode, type EntityKindCode } from "$lib/entities/entity-codes";

/** What a review covers: one calendar year, or exactly the window and filters someone was looking at. */
export type ReviewWindow =
  | { year: number }
  | { from: string; to: string; kind?: EntityKindCode; eventKind?: ConsumptionEventKindCode };

const PATH = "/stats/review";

/** The address of a review, so it can be reloaded and returned to. */
export function reviewHref(window: ReviewWindow): string {
  const params = new URLSearchParams();
  for (const [name, value] of Object.entries(window)) {
    if (value !== undefined) params.set(name, String(value));
  }
  return `${PATH}?${params}`;
}

/** Reads a review's address back, or null when it does not name a period. */
export function readReviewWindow(params: Pick<URLSearchParams, "get">): ReviewWindow | null {
  const year = Number(params.get("year"));
  if (Number.isInteger(year) && year > 0) return { year };

  const [from, to] = [params.get("from"), params.get("to")];
  if (!from || !to || !(Date.parse(from) < Date.parse(to))) return null;
  const kind = params.get("kind");
  const eventKind = Object.values(CONSUMPTION_EVENT_KIND).find((code) => code === params.get("eventKind"));
  return { from, to, kind: kind && isEntityKindCode(kind) ? kind : undefined, eventKind };
}
