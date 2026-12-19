import { describe, expect, it } from "vitest";
import { renderAssistantMarkdown } from "./assistant-markdown";
import { clock, splitCitations } from "./assistant-messages";

describe("assistant answers", () => {
  const numbers = new Map([["e1", 1], ["e2", 2]]);
  const lookup = (ref: string) => numbers.get(ref) ?? null;

  it("turns known citations into numbered source buttons and marks unknown ones", () => {
    const html = renderAssistantMarkdown("Episode 3 **fits** [e1, e9].", lookup);
    expect(html).toContain('data-citation="e1"');
    expect(html).toContain(">1</button>");
    expect(html).toContain("unverified");
    expect(html).toContain("<strong>fits</strong>");
  });

  it("never renders model-written HTML, links or images", () => {
    const html = renderAssistantMarkdown('<img src=x onerror=alert(1)> [click](https://evil.example) ![a](https://x/y.png)', lookup);
    expect(html).not.toContain("<img");
    expect(html).not.toContain("<a ");
    expect(html).toContain("click");
  });

  it("splits citation groups and formats clocks", () => {
    expect(splitCitations("a [e1,e2] b")).toEqual([{ text: "a " }, { refs: ["e1", "e2"] }, { text: " b" }]);
    expect(clock(64)).toBe("1:04");
    expect(clock(3723)).toBe("1:02:03");
  });
});
