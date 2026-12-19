import { describe, expect, it } from "vitest";
import { groupConversations } from "./assistant-conversations";

const at = (iso: string) => ({ id: iso, title: iso, updatedAt: iso }) as never;

describe("groupConversations", () => {
  it("groups by local day, newest first, skipping empty periods", () => {
    const now = new Date(2026, 11, 19, 15, 0);
    const groups = groupConversations([
      at(new Date(2026, 11, 19, 9).toISOString()),
      at(new Date(2026, 11, 18, 23).toISOString()),
      at(new Date(2026, 11, 14).toISOString()),
      at(new Date(2026, 9, 1).toISOString()),
    ], now);
    expect(groups.map((group) => [group.label, group.items.length])).toEqual([
      ["Today", 1], ["Yesterday", 1], ["Previous 7 days", 1], ["Older", 1],
    ]);
  });
});
