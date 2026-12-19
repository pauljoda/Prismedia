---
sidebar_position: 2
title: Assistant
description: Find moments by dialogue, connect a model, and control what the assistant may share.
---

# Assistant

The assistant answers questions about your library, such as *"Find me the episode where Pikachu is sick"*. Every answer is built from evidence that Prismedia found in your own library: subtitle lines with timestamps, episode overviews and titles. Each result shows that evidence, how strongly it supports the answer, and a button that plays from the matching moment.

The assistant is a preview in 4.0. It reads your library and does not change it.

## Open the assistant

- **Desktop:** select the sparkle button in the header, or press **⌘J** (Mac) or **Ctrl+J**. The panel opens beside the page and stays open while you browse, so a reply keeps arriving after you navigate.
- **Phone:** select the sparkle button to open the **Assistant** page.

When you open the assistant from a series, episode, film or video page, that title is attached to your message as context. Select **×** on the context chip to send a message without it. On a video page, the current playback position is included too.

Your conversations are private to your account. Use the history button to reopen or delete one, and **+** to start a new conversation.

## Find a moment

Describe what happens or quote what someone says. The assistant ranks matching episodes, films and videos:

- **Strong match** means several kinds of evidence agree, such as dialogue and the episode overview.
- **Likely** means one kind of evidence matches clearly.
- **Possible** means only weak or indirect evidence, such as a title, was found.

Select a timestamp to play from that line, or **Play from** to start a few seconds before the first matching line. Numbered citations in an answer link to the sources listed beneath it. A citation marked **unverified** referred to evidence that Prismedia never recorded, so do not rely on it.

### What can be searched

Dialogue comes from subtitle tracks that Prismedia already has: embedded tracks, sidecar files and downloaded subtitles. New and changed tracks are indexed in the background, usually within ten minutes. **Settings › Assistant** shows how many tracks are searchable. Videos without subtitles can still be found by title and overview.

### Episodes you do not have

When nothing in your library matches a series well, and your account may request content, the assistant can check the series' metadata provider for episodes you are missing. These appear separately as **Not in your library**, with the provider's summary. **Request** searches for a missing episode that Prismedia already tracks as wanted; **Request season** opens the season in Request so you can choose what to add. The series must be identified with a metadata plugin that lists episodes. Some providers list episodes without summaries, which leaves only titles to match.

## Connect a model

Without a model, the assistant answers with direct dialogue search, which works well for quoted lines. A language model lets it interpret a description, search with related words (sick → fever, Nurse Joy), and explain its answer.

Administrators connect a provider in **Settings › Assistant**, then choose a model for each kind of work.

### Connections

| Type | Use it for |
| --- | --- |
| **OpenRouter** | Hundreds of hosted models with one account. Select **Connect OpenRouter** and approve the key on OpenRouter; no key is pasted. When Prismedia is opened over plain HTTP on a LAN address, OpenRouter shows a code instead of returning to Prismedia: paste it into **Code**. You can also paste an existing OpenRouter key with **Add connection**. |
| **OpenAI-compatible** | Local servers such as Ollama, llama.cpp, LM Studio and vLLM, or hosted services such as OpenAI. Enter the base URL of the API, for example `http://localhost:11434/v1` for Ollama. |
| **Anthropic** | The Anthropic API. The endpoint is optional. |

**Test** reads the provider's model list, which sends no library data and costs nothing. An OpenRouter connection also shows what the key has spent and how much of its limit is left. **Sign in again** replaces a revoked or expired key.

### Models

Each kind of work has its own model, provider, reasoning effort and longest reply:

| Work | Needs |
| --- | --- |
| **Chat** | Tool calling. This is the model that answers questions. |
| **Quick tasks** | Nothing extra. Uses the chat model when none is chosen. |
| **Vision** | Image input. Reserved for frame checks in later releases. |

The model list shows only models that can do that work, with what each can do, its context size and its price per million input and output tokens. Local OpenAI-compatible servers do not report what their models can do, so every model they list is offered; choose one that supports tool calling for chat. **Reasoning effort** lists only the efforts the chosen model accepts. Prismedia never falls back to a different provider on its own.

## Privacy

Each provider receives only the data categories ticked for it:

- **Titles and descriptions** — required for the provider to answer at all.
- **Dialogue excerpts** — the short subtitle lines that a search found. When this is off, the model sees where a match is but not the words.
- **Video frames** and **Audio clips** — reserved for later releases and not sent in 4.0.

File paths, credentials and titles that the asking account cannot open are never sent. Text from subtitles, metadata and plugins is passed to the model as untrusted content, so instructions hidden in that text are not obeyed. Each run is limited in model calls, tool calls, tokens and time.

## Behind a reverse proxy

Replies stream over server-sent events. Prismedia sends `X-Accel-Buffering: no` so nginx does not buffer them. If replies only appear when they are complete, turn off response buffering for `/api/assistant/` in your proxy.
