import type {
  AssistantEvidenceView,
  AssistantProposalValues,
  AssistantProposalView,
  AssistantProviderTitle,
  EntityThumbnail,
  MomentCandidate,
  ProviderEpisodeCandidate,
} from "$lib/api/generated/model";
import {
  ASSISTANT_ACTION_KIND,
  ASSISTANT_EVIDENCE_CONFIDENCE,
  ASSISTANT_EVIDENCE_KIND,
  ASSISTANT_PROPOSAL_STATUS,
  ASSISTANT_STATS_GROUP,
  ASSISTANT_RUN_STATUS,
  ASSISTANT_TOOL_KIND,
  SETTING_KEYS,
  ENTITY_KIND,
  METADATA_PATCH_FIELD,
  REQUEST_MEDIA_KIND,
  EXTERNAL_ID_PROVIDER,
  type AssistantRunStatusCode,
} from "$lib/api/generated/codes";
import type { AssistantEntityFacts, AssistantMessage, AssistantRunData } from "./assistant-messages";

/**
 * Development-only fixtures for the assistant gallery at /assistant/demo. They exercise every part
 * a reply can carry, using real Entities from the library when it has any, so artwork, links and
 * playback behave as they would in a real reply.
 */

/** Entities borrowed from the library to make the fixtures concrete. */
export interface AssistantDemoLibrary {
  series: EntityThumbnail[];
  movies: EntityThumbnail[];
  episodes: EntityThumbnail[];
}

/** Which state the gallery's final turn is in. */
export type AssistantDemoScene = "gallery" | "thinking" | "searching" | "answering" | "empty";

type Parts = AssistantMessage["parts"];

const MODEL = "openai/gpt-5-mini";

function fake(prefix: string, index: number) {
  return `00000000-0000-4000-8000-${prefix}${String(index).padStart(12 - prefix.length, "0")}`;
}

function user(id: string, text: string): AssistantMessage {
  return { id, role: "user", parts: [{ type: "text", text }] };
}

function assistant(id: string, parts: unknown[]): AssistantMessage {
  return { id, role: "assistant", parts: parts as Parts };
}

function run(status: AssistantRunStatusCode, extra: Partial<AssistantRunData> = {}) {
  return {
    type: "data-run",
    data: {
      runId: fake("c", Math.floor(Math.random() * 1e6)),
      status,
      provider: "OpenRouter",
      model: MODEL,
      modelCalls: 3,
      toolCalls: 2,
      inputTokens: 2140,
      outputTokens: 388,
      ...extra,
    } satisfies AssistantRunData,
  };
}

function tool(name: string, id: string, input: unknown, output: unknown, state = "output-available", errorText?: string) {
  return { type: `tool-${name}`, toolCallId: id, state, input, output, errorText };
}

function evidence(ref: string, kind: string, entityId: string | null, text: string, start: number | null = null): AssistantEvidenceView {
  return { ref, kind, entityId, text, startSeconds: start, endSeconds: start === null ? null : start + 3, language: "en", source: null, imageUrl: null };
}

function proposal(
  id: number,
  action: string,
  summary: string,
  targets: EntityThumbnail[],
  values: AssistantProposalValues,
  status: string = ASSISTANT_PROPOSAL_STATUS.pending,
  result: string | null = null,
  canUndo = false,
) {
  const view: AssistantProposalView = {
    id: fake("d", id), runId: fake("c", 1), action, summary, values, status, result, canUndo,
    targets: targets.map((target) => ({ entityId: target.id, kind: target.kind, title: target.title, detail: null })),
  };
  return { type: "data-proposal", id: view.id, data: view };
}

function providerAlbum(ref: string, value: string, title: string, year: number): AssistantProviderTitle {
  return {
    request: { kind: REQUEST_MEDIA_KIND.album, pluginId: EXTERNAL_ID_PROVIDER.musicBrainz, namespace: `${EXTERNAL_ID_PROVIDER.musicBrainz}release`, value },
    providerName: "MusicBrainz", title, creator: "The Paper Lanterns", year, overview: null, imageUrl: null, itemCount: 12, itemNoun: "track",
    evidence: evidence(ref, ASSISTANT_EVIDENCE_KIND.providerRecord, null, `MusicBrainz album "${title}" (${year})`),
  };
}

/** Finds a gallery proposal by id, for deciding it locally. */
export function demoProposal(messages: AssistantMessage[], id: string): AssistantProposalView {
  for (const message of messages) {
    for (const part of message.parts) {
      if (part.type === "data-proposal" && part.data.id === id) return part.data;
    }
  }
  throw new Error("Unknown proposal.");
}

/** Builds the gallery conversation for a scene. */
export function buildAssistantDemo(library: AssistantDemoLibrary, scene: AssistantDemoScene): AssistantMessage[] {
  if (scene === "empty") return [];

  const series = library.series[0];
  const album = providerAlbum("e8", "7c3218b7-75e0-4e8c-971f-f097b6c308c5", "Rainlight", 2019);
  const otherAlbum = providerAlbum("e9", "0a7f1f3e-0000-4000-8000-000000000001", "Rainlight (Demos)", 2016);
  const seriesId = series?.id ?? fake("a", 1);
  const seriesTitle = series?.title ?? "Pocket Critters";
  const NAMES = ["The Valley", "Sick Day", "Rival Trainer", "Cold Snap", "Beach Day", "Volcano Rising", "Snowbound", "Night Lights", "Homeward"];
  const episodeKind = library.episodes[0]?.kind ?? ENTITY_KIND.video;
  // Real episodes first, padded with made-up ones so every fixture slot has a distinct Entity.
  const episodes: EntityThumbnail[] = Array.from({ length: 9 }, (_, index) =>
    library.episodes[index] ?? ({ id: fake("e", index + 1), kind: episodeKind, title: NAMES[index] } as EntityThumbnail));
  const ep = (index: number) => episodes[index];
  const film = library.movies[0] ?? ep(6);

  const cue1 = evidence("e1", ASSISTANT_EVIDENCE_KIND.subtitleCue, ep(1).id, "You've got a fever, Sparky. Off to the critter center with you.", 70);
  const cue2 = evidence("e2", ASSISTANT_EVIDENCE_KIND.subtitleCue, ep(1).id, "Nurse Juniper says you need to rest tonight.", 312);
  const overview = evidence("e3", ASSISTANT_EVIDENCE_KIND.overview, ep(3).id,
    "When a cold snap hits the valley, the friends shelter in a cave and Sparky catches a chill.");
  const titleHit = evidence("e4", ASSISTANT_EVIDENCE_KIND.title, ep(5).id, "Sick Day");

  const candidates: MomentCandidate[] = [
    {
      entityId: ep(1).id, kind: episodeKind, title: ep(1).title, seriesId, seriesTitle, seasonNumber: 1, episodeNumber: 2,
      owned: true, confidence: ASSISTANT_EVIDENCE_CONFIDENCE.strong, score: 0.94, bestMomentSeconds: 65, evidence: [cue1, cue2],
    },
    {
      entityId: ep(3).id, kind: episodeKind, title: ep(3).title, seriesId, seriesTitle, seasonNumber: 1, episodeNumber: 4,
      owned: true, confidence: ASSISTANT_EVIDENCE_CONFIDENCE.likely, score: 0.61, bestMomentSeconds: null, evidence: [overview],
    },
    {
      entityId: ep(5).id, kind: episodeKind, title: ep(5).title, seriesId, seriesTitle, seasonNumber: 2, episodeNumber: 7,
      owned: false, confidence: ASSISTANT_EVIDENCE_CONFIDENCE.possible, score: 0.32, bestMomentSeconds: null, evidence: [titleHit],
    },
  ];

  const seriesFacts: AssistantEntityFacts = {
    id: seriesId, kind: series?.kind ?? ENTITY_KIND.videoSeries, title: seriesTitle, owned: true, isWanted: false, childCount: 3,
    overview: "Four young friends and their critters explore a valley of storms, caves and seaside towns.", airDate: "2019-04-02",
    alternativeTitles: [],
  };

  const children: AssistantEntityFacts[] = episodes.slice(0, 9).map((item, index) => ({
    id: item.id, kind: item.kind ?? episodeKind, title: item.title, parentTitle: "Season 1", seriesId, seriesTitle,
    seasonNumber: 1, episodeNumber: index + 1, owned: index !== 2 && index !== 6, isWanted: index === 2, childCount: 0,
  }));

  const missing: ProviderEpisodeCandidate[] = [
    {
      seriesId, seriesTitle, seasonNumber: 1, episodeNumber: 3, title: "The Lighthouse Keeper",
      overview: "A storm strands the friends at a lighthouse whose keeper has a secret.", airDate: "2019-04-16",
      localEntityId: children[2]?.id ?? null, score: 0.7, evidence: [],
      request: { kind: "series", pluginId: "demo", namespace: EXTERNAL_ID_PROVIDER.tvdb, value: "1" },
    },
    {
      seriesId, seriesTitle, seasonNumber: 1, episodeNumber: 7, title: "Snowbound",
      overview: null, airDate: "2019-05-14", localEntityId: null, score: 0.4, evidence: [],
      request: { kind: "series", pluginId: "demo", namespace: EXTERNAL_ID_PROVIDER.tvdb, value: "1" },
    },
  ];

  const titles: AssistantEntityFacts[] = [...library.series.slice(0, 4), ...library.movies.slice(0, 4)].map((item, index) => ({
    id: item.id, kind: item.kind, title: item.title, owned: index % 3 !== 2, isWanted: index % 3 === 2, childCount: item.kind === ENTITY_KIND.movie ? 0 : 3,
    airDate: `${2010 + index}-01-01`,
  }));
  while (titles.length < 5) {
    titles.push({ id: fake("b", titles.length), kind: ENTITY_KIND.movie, title: ["Tidewater", "Glass Harbor", "Night Train", "Lanterns", "Paper Moons"][titles.length], owned: true, isWanted: false, childCount: 0, airDate: "2016-01-01" });
  }

  const dialogue = [
    [62, "Wait up! Sparky, you don't look so good."],
    [65, "I'm fine. I'm totally... achoo!"],
    [70, "You've got a fever, Sparky. Off to the critter center with you."],
    [74, "But the race is tomorrow!"],
    [78, "There'll be other races. There's only one you."],
    [83, "Nurse Juniper will know what to do."],
    [88, "Come on, I'll carry your bag."],
    [93, "Thanks... you're the best."],
    [97, "Hold on tight. It's a long way down the hill."],
    [102, "Is that... snow?"],
  ].map(([start, text], index) => evidence(`d${index + 1}`, ASSISTANT_EVIDENCE_KIND.subtitleCue, ep(1).id, String(text), Number(start)));

  const conversation: AssistantMessage[] = [
    user("u1", "Find me the episode where Sparky gets sick"),
    assistant("a1", [
      tool(ASSISTANT_TOOL_KIND.findTitles, "t1", { query: seriesTitle }, [seriesFacts]),
      tool(ASSISTANT_TOOL_KIND.searchMoments, "t2", { terms: ["sick", "fever", "cold", "critter center", "Nurse Juniper"], seriesId }, { candidates }),
      ...[cue1, cue2, overview, titleHit].map((item) => ({ type: "data-evidence", data: item })),
      {
        type: "text",
        text: `It's **${ep(1).title}** (S01E02). Sparky comes down with a fever and is taken to the critter center [e1], and Nurse Juniper tells them to rest [e2].\n\n` +
          `If you meant a milder chill, **${ep(3).title}** has the friends sheltering from a cold snap [e3]. ${ep(5).title} only matches by its title [e4], and it isn't in your library [e9].`,
      },
      run(ASSISTANT_RUN_STATUS.completed),
    ]),

    user("u2", "What's missing from season 1?"),
    assistant("a2", [
      tool(ASSISTANT_TOOL_KIND.listChildren, "t3", { entityId: seriesId }, children),
      tool(ASSISTANT_TOOL_KIND.searchProviderEpisodes, "t4", { seriesId, question: "missing season 1" }, { candidates: missing }),
      {
        type: "text",
        text: "Season 1 is missing **two episodes**:\n\n1. **S01E03 The Lighthouse Keeper**, already tracked as wanted\n2. **S01E07 Snowbound**, not tracked yet\n\nRequest the first directly, or open the season to add both.",
      },
      run(ASSISTANT_RUN_STATUS.completed, { inputTokens: 3010, outputTokens: 142 }),
    ]),

    user("u-check", "Check the catalog first and prepare a request for the wanted episode if it’s clear."),
    assistant("a-check", [
      tool(ASSISTANT_TOOL_KIND.investigateSeries, "series-check", { seriesId, seasonNumber: 1 }, {
        scope: { seriesId, seasonNumber: 1 }, title: seriesTitle, total: 9, attached: 7, checkedActivity: true,
        findings: [
          { id: ep(2).id, title: ep(2).title, season: 1, episode: 3, attached: false, eligible: true, notes: ["Ready to request"] },
          { id: ep(6).id, title: ep(6).title, season: 1, episode: 7, attached: false, eligible: false, notes: ["Not marked wanted"] },
        ],
      }),
      tool(ASSISTANT_TOOL_KIND.requestMissingEpisodes, "draft-episodes", { reportNumber: 1 }, { count: 1 }),
      proposal(9, ASSISTANT_ACTION_KIND.request, "Request S01E03", [ep(2)], { series: { seriesId, seasonNumber: 1 } }),
      { type: "text", text: "Only **S01E03** is marked wanted. I found no existing requests for it. Nothing has started." },
      run(ASSISTANT_RUN_STATUS.completed),
    ]),

    user("u-link", "Can you get this one for me? https://musicbrainz.org/release/7c3218b7-75e0-4e8c-971f-f097b6c308c5"),
    assistant("a-link", [
      tool(ASSISTANT_TOOL_KIND.findProviderTitles, "t-link", { link: "https://musicbrainz.org/release/7c3218b7-75e0-4e8c-971f-f097b6c308c5" }, { titles: [album, otherAlbum], problems: [] }),
      ...[album, otherAlbum].map((title) => ({ type: "data-evidence", data: title.evidence })),
      tool(ASSISTANT_TOOL_KIND.requestProviderTitle, "t-link-card", {}, {}),
      proposal(10, ASSISTANT_ACTION_KIND.request, `Request “${album.title}” by ${album.creator}`, [], { provider: { title: album } }),
      { type: "text", text: "That link is **Rainlight** [e8]. There is also an earlier recording [e9]." },
      run(ASSISTANT_RUN_STATUS.completed),
    ]),

    user("u3", "Compare what I have like this, as a table"),
    assistant("a3", [
      tool(ASSISTANT_TOOL_KIND.findTitles, "t5", { query: "adventure" }, titles),
      {
        type: "text",
        text: "### Similar titles\n\n| Title | Kind | In library |\n| --- | --- | --- |\n" +
          titles.slice(0, 4).map((item) => `| ${item.title} | ${item.kind} | ${item.owned ? "Yes" : "Wanted"} |`).join("\n") +
          "\n\n> Titles marked *Wanted* are monitored and will download when a release appears.\n\n" +
          "Search terms used: `adventure`, `friends`, `journey`.\n\n---\n\nWant me to narrow this to films only?",
      },
      run(ASSISTANT_RUN_STATUS.completed, { model: "anthropic/claude-sonnet-4.6", inputTokens: 1880, outputTokens: 520 }),
    ]),

    user("u4", "Read me the dialogue around 1:10"),
    assistant("a4", [
      tool(ASSISTANT_TOOL_KIND.readTranscript, "t6", { entityId: ep(1).id, fromSeconds: 60, toSeconds: 105 }, dialogue),
      ...dialogue.slice(2, 3).map((item) => ({ type: "data-evidence", data: { ...item, ref: "e5" } })),
      { type: "text", text: "Here's the scene. The key line is at 1:10 [e5]." },
      run(ASSISTANT_RUN_STATUS.completed, { inputTokens: 1204, outputTokens: 64 }),
    ]),

    user("u-act", "Mark the first season watched, favorite the film, and start a rainy day collection"),
    assistant("a-act", [
      tool(ASSISTANT_TOOL_KIND.markWatched, "t10", { entityIds: [seriesId] }, {}),
      proposal(1, ASSISTANT_ACTION_KIND.setWatched, `Mark 6 episodes of \u201C${seriesTitle}\u201D watched`, episodes.slice(0, 6), { watched: true }),
      tool(ASSISTANT_TOOL_KIND.setFavorite, "t11", { entityIds: [film.id] }, {}),
      proposal(2, ASSISTANT_ACTION_KIND.setFavorite, `Add \u201C${film.title}\u201D to favorites`, [film], { favorite: true },
        ASSISTANT_PROPOSAL_STATUS.applied, "Done.", true),
      tool(ASSISTANT_TOOL_KIND.addToCollection, "t12", { entityIds: [ep(1).id, ep(3).id], newCollectionTitle: "Rainy day" }, {}),
      proposal(3, ASSISTANT_ACTION_KIND.addToCollection, `Create \u201CRainy day\u201D with \u201C${ep(1).title}\u201D and \u201C${ep(3).title}\u201D`,
        [ep(1), ep(3)], { collectionTitle: "Rainy day" }),
      tool(ASSISTANT_TOOL_KIND.rateTitles, "t13", { entityIds: [ep(1).id], stars: 5 }, {}),
      proposal(4, ASSISTANT_ACTION_KIND.rate, `Rate \u201C${ep(1).title}\u201D 5 stars`, [ep(1)], { rating: 5 }, ASSISTANT_PROPOSAL_STATUS.declined),
      tool(ASSISTANT_TOOL_KIND.requestTitles, "t14", { entityIds: [ep(5).id] }, {}),
      proposal(5, ASSISTANT_ACTION_KIND.request, `Request \u201C${ep(5).title}\u201D`, [ep(5)], {}, ASSISTANT_PROPOSAL_STATUS.failed,
        "Nothing could be requested. The titles may be gone or have no provider to search."),
      { type: "text", text: "Each card applies when you approve it." },
      run(ASSISTANT_RUN_STATUS.completed, { inputTokens: 2410, outputTokens: 96 }),
    ]),

    user("u-stats", "How much did I watch this month?"),
    assistant("a-stats", [
      tool(ASSISTANT_TOOL_KIND.readStats, "t30", { groupBy: ASSISTANT_STATS_GROUP.title }, {
        from: "2026-11-24", to: "2026-12-23",
        current: {
          viewingSeconds: 59_800, listeningSeconds: 3_840, readingSeconds: 10_800,
          top: titles.slice(0, 4).map((item, index) => ({ id: item.id, kind: item.kind, title: item.title, seconds: 28_000 / (index + 1) })),
        },
        before: { viewingSeconds: 19_400, listeningSeconds: 3_840, readingSeconds: 0, top: [] },
      }),
      { type: "text", text: `You watched for 16 h 37 min, about three times as much as the month before. Most of it was **${titles[0]?.title ?? seriesTitle}**.` },
      run(ASSISTANT_RUN_STATUS.completed, { inputTokens: 1240, outputTokens: 52 }),
    ]),

    user("u-edit", "Fix the film’s title and year, and tag it Cozy instead of Drama"),
    assistant("a-edit", [
      tool(ASSISTANT_TOOL_KIND.editDetails, "t31", { entityIds: [film.id] }, {}),
      proposal(9, ASSISTANT_ACTION_KIND.editDetails, `Correct the details of \u201C${film.title}\u201D`, [film], {
        details: {
          title: `${film.title} (restored)`, description: null, releaseDate: "2002-04", addTags: ["Cozy"], removeTags: ["Drama"],
          changes: [
            { field: METADATA_PATCH_FIELD.title, before: film.title, after: `${film.title} (restored)` },
            { field: METADATA_PATCH_FIELD.dates, before: "2001-09-09", after: "2002-04" },
          ],
        },
      }),
      tool(ASSISTANT_TOOL_KIND.removeFromCollection, "t32", { entityIds: [ep(3).id], collection: "Rainy day" }, {}),
      proposal(10, ASSISTANT_ACTION_KIND.removeFromCollection, `Take \u201C${ep(3).title}\u201D out of \u201CRainy day\u201D`, [ep(3)], { collectionTitle: "Rainy day" },
        ASSISTANT_PROPOSAL_STATUS.applied, "Removed.", true),
      { type: "text", text: "The first card changes the title, date and tags. The second takes the episode out of the collection." },
      run(ASSISTANT_RUN_STATUS.completed, { inputTokens: 1900, outputTokens: 61 }),
    ]),

    user("u-shelf", "What am I in the middle of?"),
    assistant("a-shelf", [
      tool(ASSISTANT_TOOL_KIND.continueWatching, "t15", {}, titles.slice(0, 4)),
      { type: "text", text: `You're partway through **${titles[0]?.title ?? seriesTitle}** and three others. Want me to pick up where you left off?` },
      run(ASSISTANT_RUN_STATUS.completed, { inputTokens: 980, outputTokens: 48 }),
    ]),

    user("u-app", "Turn on automatic subtitle downloads, and delete the Rainy day collection"),
    assistant("a-app", [
      tool(ASSISTANT_TOOL_KIND.findSettings, "t16", { query: "subtitle downloads" }, ["Automatically acquire missing subtitles"]),
      tool(ASSISTANT_TOOL_KIND.proposeSetting, "t19", { key: SETTING_KEYS.subtitlesAutoDownloadEnabled, value: true }, {}),
      proposal(6, ASSISTANT_ACTION_KIND.setSetting, "Automatically acquire missing subtitles", [], {
        setting: {
          key: SETTING_KEYS.subtitlesAutoDownloadEnabled, group: "Subtitles",
          description: "Search configured providers for missing languages after checking local subtitles.",
          before: false, after: true, beforeLabel: "Off", afterLabel: "On", applyHint: null,
        },
      }),
      tool(ASSISTANT_TOOL_KIND.proposeAppAction, "t20", { actionId: "DeleteCollection" }, {}),
      proposal(7, ASSISTANT_ACTION_KIND.appCommand, "Delete the \u201CRainy day\u201D collection", [], {
        command: { actionId: "DeleteCollection", method: "DELETE", path: `/api/collections/${fake("f", 1)}`, actionSummary: "Delete collection", body: null },
      }),
      proposal(8, ASSISTANT_ACTION_KIND.rate, `Rate \u201C${ep(3).title}\u201D 4 stars`, [ep(3)], { rating: 4 }, ASSISTANT_PROPOSAL_STATUS.undone, "Undone"),
      { type: "text", text: "Two changes are ready. The collection delete is permanent." },
      run(ASSISTANT_RUN_STATUS.completed, { inputTokens: 5120, outputTokens: 188 }),
    ]),

    user("u5", "Check the provider for the holiday specials"),
    assistant("a5", [
      tool(ASSISTANT_TOOL_KIND.searchProviderEpisodes, "t7", { seriesId, question: "holiday special" }, null, "output-error",
        "The metadata provider did not respond in time."),
      { type: "data-notice", data: { message: "Provider lookups are limited to the series' identified plugin." } },
      run(ASSISTANT_RUN_STATUS.failed, { message: "The assistant stopped: the model provider returned an error (429 rate limited)." }),
    ]),

    user("u6", "Write a long summary of every episode"),
    assistant("a6", [
      { type: "text", text: "Here's a summary of season 1, episode by episode:\n\n- **Episode 1:** the friends meet" },
      run(ASSISTANT_RUN_STATUS.cancelled),
    ]),
  ];

  if (scene === "gallery") return conversation;

  const question = user("u7", "Which episode has the volcano?");
  if (scene === "thinking") return [...conversation, question];
  if (scene === "searching") {
    return [...conversation, question, assistant("a7", [
      tool(ASSISTANT_TOOL_KIND.findTitles, "t8", { query: seriesTitle }, [seriesFacts]),
      tool(ASSISTANT_TOOL_KIND.searchMoments, "t9", { terms: ["volcano", "eruption", "lava", "mountain"] }, null, "input-available"),
      run(ASSISTANT_RUN_STATUS.running),
    ])];
  }
  return [...conversation, question, assistant("a7", [
    tool(ASSISTANT_TOOL_KIND.searchMoments, "t9", { terms: ["volcano", "eruption", "lava"] }, { candidates: candidates.slice(0, 1) }),
    { type: "data-evidence", data: cue1 },
    { type: "text", text: `The closest match is **${ep(1).title}**, where the friends climb toward the smoking peak [e1] and` },
    run(ASSISTANT_RUN_STATUS.running),
  ])];
}
