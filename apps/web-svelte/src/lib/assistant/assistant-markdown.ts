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
export function renderAssistantMarkdown(text: string, citationNumber: (ref: string) => number | null): string {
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
  renderer.link = ({ tokens: inner }) => renderer.parser.parseInline(inner);
  renderer.image = ({ text: alt }) => escapeHtml(alt);
  const html = marked.parse(source, { renderer, async: false, gfm: true, breaks: true }) as string;
  return html.replace(/⁣(\d+)⁣/g, (_, index: string) => tokens[Number(index)] ?? "");
}
