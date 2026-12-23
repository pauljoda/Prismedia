import { marked } from "marked";
import { splitCitations } from "./assistant-messages";

function escapeHtml(value: string): string {
  return value.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
}

/**
 * Renders model-written answer text. Model output is untrusted: raw HTML, links and images are
 * dropped to plain text, and evidence citations become numbered buttons that the transcript
 * wires to its sources. Unknown references render as a non-interactive "unverified" marker.
 */
export type AssistantLink = { title: string; href: string | undefined };

export function renderAssistantMarkdown(text: string, citationNumber: (ref: string) => number | null,
  entities?: ReadonlyMap<string, AssistantLink>) {
  // Only collect destinations that actually become safe, clickable links. Examples in
  // code blocks, image syntax, malformed links and unknown ids must never summon cards.
  const linked = new Set<string>();
  const tokens: string[] = [];
  const source = splitCitations(text)
    .map((piece) => {
      if ("text" in piece) return piece.text;
      const html = piece.refs
        .map((ref) => {
          const number = citationNumber(ref);
          return number === null
            ? `<span class="assistant-citation assistant-citation-unverified" title="No matching evidence">unverified</span>`
            : `<button type="button" class="assistant-citation" data-citation="${escapeHtml(ref)}" aria-label="Source ${number}">${number}</button>`;
        })
        .join("");
      tokens.push(html);
      return `⁣${tokens.length - 1}⁣`;
    })
    .join("");

  const renderer = new marked.Renderer();
  renderer.html = ({ text: raw }) => escapeHtml(raw);
  renderer.link = ({ href, tokens: inner }) => {
    // Only the app's own route and catalog title may become clickable. Never emit the model's URL.
    // Some models put the kind of item before the id instead of "entity", so any plain word is accepted.
    const id = /^[a-z-]+:([0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12})$/i.exec(href)?.[1]?.toLowerCase();
    const item = id && entities?.get(id);
    if (!item || !item.href || !/^\/(?![\/\\])/.test(item.href)) return renderer.parser.parseInline(inner);
    linked.add(id);
    return `<a data-entity href="${escapeHtml(item.href)}">${escapeHtml(item.title)}</a>`;
  };
  renderer.image = ({ text: alt }) => escapeHtml(alt);
  const html = marked.parse(source, { renderer, async: false, gfm: true, breaks: true }) as string;
  return { linked, html: html.replace(/⁣(\d+)⁣/g, (_, index: string) => tokens[Number(index)] ?? "") };
}
