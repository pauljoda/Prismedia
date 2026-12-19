import type { AssistantConversationSummary } from "$lib/api/generated/model";

/** Conversations last used in one period. */
export interface ConversationGroup {
  label: string;
  items: AssistantConversationSummary[];
}

const DAY = 86_400_000;

/** Groups conversations (newest first) into Today, Yesterday, Previous 7 days, Previous 30 days and Older. */
export function groupConversations(items: readonly AssistantConversationSummary[], now: Date): ConversationGroup[] {
  const startOfToday = new Date(now.getFullYear(), now.getMonth(), now.getDate()).getTime();
  const bounds: Array<[string, number]> = [
    ["Today", startOfToday],
    ["Yesterday", startOfToday - DAY],
    ["Previous 7 days", startOfToday - 7 * DAY],
    ["Previous 30 days", startOfToday - 30 * DAY],
    ["Older", Number.NEGATIVE_INFINITY],
  ];
  const groups: ConversationGroup[] = [];
  for (const item of items) {
    const at = new Date(item.updatedAt).getTime();
    const label = bounds.find(([, from]) => at >= from)![0];
    let group = groups.find((candidate) => candidate.label === label);
    if (!group) groups.push((group = { label, items: [] }));
    group.items.push(item);
  }
  return groups;
}
