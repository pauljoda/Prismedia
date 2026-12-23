import { describe, expect, it } from "vitest";
import { renderAssistantMarkdown } from "./assistant-markdown";
import { clock, splitCitations } from "./assistant-messages";

describe("assistant answers", () => {
  const numbers = new Map([["e1", 1], ["e2", 2]]);
  const lookup = (ref: string) => numbers.get(ref) ?? null;

  it("turns known citations into numbered source buttons and marks unknown ones", () => {
    const { html } = renderAssistantMarkdown("Episode 3 **fits** [e1, e9].", lookup);
    expect(html).toContain('data-citation="e1"');
    expect(html).toContain(">1</button>");
    expect(html).toContain("unverified");
    expect(html).toContain("<strong>fits</strong>");
  });

  it("never renders model-written HTML, links or images", () => {
    const { html } = renderAssistantMarkdown('<img src=x onerror=alert(1)> [click](https://evil.example) ![a](https://x/y.png)', lookup);
    expect(html).not.toContain("<img");
    expect(html).not.toContain("<a ");
    expect(html).toContain("click");
  });

  it("links only catalog results from this reply using the actual title and route", () => {
    const id = "ad000000-1111-2222-3333-444444444444";
    const other = "ad000000-1111-2222-3333-555555555555";
    const links = new Map([[id, { title: "Me & <you>", href: "/videos/" + id }]]);
    const { html } = renderAssistantMarkdown(`[wrong](entity:${id.toUpperCase()}) [e1] [missing](entity:${other}) [bad](entity:${id}?x)`, lookup, links);
    expect(html).toContain(`href="/videos/${id}">Me &amp; &lt;you&gt;</a>`);
    expect(html.match(/<a /g)).toHaveLength(1);
    expect(html).toContain('data-citation="e1"');
    expect(html).toContain("missing");
  });

  it("links a title when the model writes its kind before the id", () => {
    const id = "ad000000-1111-2222-3333-444444444444";
    const links = new Map([[id, { title: "Otter Space", href: "/movies/" + id }]]);
    const { html, linked } = renderAssistantMarkdown(`[Otter Space](movie:${id}) [out](https://evil.example/${id})`, lookup, links);
    expect(html.match(/<a /g)).toHaveLength(1);
    expect(html).toContain(`href="/movies/${id}"`);
    expect([...linked]).toEqual([id]);
  });

  it("splits citation groups and formats clocks", () => {
    expect(splitCitations("a [e1,e2] b")).toEqual([{ text: "a " }, { refs: ["e1", "e2"] }, { text: " b" }]);
    expect(clock(64)).toBe("1:04");
    expect(clock(3723)).toBe("1:02:03");
  });
});
