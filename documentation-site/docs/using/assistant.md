---
sidebar_position: 2
title: Assistant
description: Ask what to watch, find moments by dialogue, connect a model, and control what the assistant may share.
---

# Assistant

The assistant answers questions about your library, such as *"What should I watch tonight?"* or *"Find me the episode where Pikachu is sick"*. Answers are built from what Prismedia finds in your own library: titles and their details, your progress and ratings, and subtitle lines with timestamps.

The assistant is a preview in 4.0. Changes require approval. When you approve a recurring AI Upgrade plan, the worker can download and replace episodes within that plan without asking again.

Administrators can turn off **Enable AI for this server** in **Settings › Assistant**. This hides the assistant across devices, blocks assistant requests and suspends background AI work. Existing downloads remain in Downloads. Saved conversations, models and plans remain available when AI returns. The 30-day recovery clock continues while AI is off.

## Open the assistant

- **Sidebar:** select **Assistant** under Overview to open the full page.
- **Desktop:** select the sparkle button in the header, or press **⌘J** (Mac) or **Ctrl+J**. The panel opens beside the page and stays open while you browse, so a reply keeps arriving after you navigate.
- **Phone:** select the sparkle button to open the **Assistant** page.

When you open the assistant from a series, episode, film or video page, that title is attached to your message as context. Select **×** on the context chip to send a message without it. On a video page, the current playback position is included too.

To include other items in web chat, choose **+ › Add context** and search your library. Select a result to add it, then keep searching or choose **Done**. You can include up to eight items per message, counting the current page. Use **×** to remove any of them. Removing a playing video also removes its playback position.

For example, select two films and ask *“Which of these is shorter, and have I watched either?”* Items you add stay in the draft as you browse. They clear when you send the message or switch chats. Retrying the message uses the original selection, subject to your current access.

A conversation that used NSFW mode is visible only while that mode is on and your account has permission. This includes its tasks, approvals and earlier messages, since a reply may quote previous turns. Turning the mode off clears the draft and closes access without deleting your history.

Drag the panel's inner edge to make it wider or narrower; double-click the edge to restore its width. With the edge focused, the arrow keys resize it too.

Select **Full page** (the expand button) to move the conversation into the page. Your conversations are listed beside the chat, newest first, with a search box and **New chat**. Each conversation has its own address, so you can reload or bookmark it. Select **Side panel** to return to the page you came from with the panel open. On a phone, the conversation list opens from the button at the top left.

Administrators see a settings button in the assistant's header that opens **Settings › Assistant**. Until a model is connected, an empty conversation shows the steps to connect one.

Your conversations are private to your account. Use the history button in the panel, or the list on the full page, to reopen one. On the full page, each conversation's **⋯** menu renames or deletes it.

An empty chat offers three starter prompts that work with any library. Select one to edit it before sending, or choose **Shuffle** for another set. Suggestions rotate when you start a new chat.

### Follow longer tasks

Select **Tasks** above the conversation to keep an eye on work across your chats. The list stays open in this tab as you switch conversations. It shows up to 50 tasks, with active and paused work first, then pending reviews and recent history. Expand a task for tool steps, timing and limits. **Open chat** takes you to its evidence and approval cards.

Each message normally has five active minutes, 12 model calls and 24 tool calls. Choose **Extended** before sending to allow 20 active minutes, 32 model calls and 64 tool calls for that message. This may cost more. Prismedia checks reported token usage between steps against a 200,000 token threshold, or 500,000 for Extended. A single call can cross that threshold.

When a question needs more lookups than its limit allows, the assistant answers with what it found and says what it could not check. Ask for the rest in your next message, or start again with **Extended**.

- **Pause** waits for the current response and its tools to finish. A final answer may complete first.
- **Resume** uses the remaining limits and checks your access again. The assistant may reread evidence. If the original model changed or became unavailable, start a new task.
- **Stop** keeps partial results. Check any outstanding cards before approving changes.

Switching chats or closing the page leaves the worker running. If a worker is interrupted, the task can be marked failed. Its partial history remains available.

### Work with messages

- **Copy** copies a message without its citation numbers.
- **Try again** answers your last message again, using the model now chosen.
- **Edit** changes your last message and answers it again. The earlier answer is replaced.
- Replies with approval cards keep their history and Undo. Send a follow-up to revise one.
- Each model answer shows its model and reported tokens. Select the cost above the conversation for input and output totals, including replaced attempts. Estimates use reported tokens and rates at execution time. Missing prices or usage produce a partial or unavailable estimate. Actual bills can differ due to caching, discounts or other fees.
- In an empty message box, **↑** edits your last message. **Esc** stops a reply.

### What a reply shows

The steps the assistant took fold into one line above the reply. Open it to see each step and the words it searched for. What the steps found appears with artwork:

- **Moments** with the matching lines and a button that plays from each one.
- **Titles** it found, with their year and length, as posters you can open.
- **Activity**: time spent watching, listening and reading, with what took the most time.
- **Episodes** it listed, with which ones are in your library.
- **Dialogue** it read, line by line with timestamps.
- **Missing episodes** from the series' metadata provider, with **Request**.

### Follow up on a list

Ask *“Show me the latest movies”*, then *“Add the second and fourth to a collection called Weekend.”* The assistant reads back up to 30 earlier messages, or about 32,000 characters, so it remembers what you said at the start of most chats. In a longer chat, the oldest messages drop out first. It can also read the original lists again in their order. A title that became unavailable keeps its position.

The assistant can see whether earlier cards are pending, applied, declined, failed or undone. You still approve changes on the card.

### Choose a model

Open the model menu under the message box. If both are available, choose **ChatGPT plan** or **API key** to filter the list. **All connections** lets you narrow it to one account or server. Local servers appear with API connections.

Choose a model in the filtered list to switch connections. You can leave both connections enabled. Check the **Plan** or **API** badge beside the model before sending.

Search by name, model ID, lab or connection. Select a lab icon or the star to narrow the list. Favorites are private to your account in this browser. **Filters** can sort by input price or narrow by rates, context size and capabilities. Rates are in USD per million input or output tokens. **Reset** clears the filters.

Select a model, then choose a reasoning effort if available. The next message saves the choice to this conversation. A new chat starts with the configured default. Administrators can browse compatible models on enabled connections. Other accounts see only the models offered in **Chat menu**.

## Attach a screenshot or file

In web chat, paste a screenshot into the prompt, drop files onto it or choose **+ › Attach files**. Plain text still pastes into the message. **Extended investigation** also lives under **+**.

Files upload in 8 MiB chunks to private temporary storage on your server. You can retry an interrupted upload in the open draft or remove it with **×**. Up to six files can go in a message. Each file can be up to 8 GiB, or 250 GiB for administrators, subject to free space. Each account can stage 32 files totaling up to 12 GiB, or 300 GiB for administrators. Temporary files expire 24 hours after upload starts.

When you send a message, the model receives file names and sizes. To let it see more, enable **Chat attachments** for the connection under **Settings › Assistant**, then check the sharing box on each attachment. Choose an image-capable model for screenshots. Prismedia sends a resized JPEG for PNG, JPEG or WebP images up to 20 MiB and 20 megapixels, or the first 4,000 characters of a TXT, Markdown, SRT, VTT, CSV, JSON or log file. Check screenshots and logs for private information first. The temporary file expiry does not delete conversation history.

Administrators can ask for a move in the message that includes the file. For example, *“Move this video into the Incoming folder in Movies.”* Review the file name and destination before approving. Prismedia uses the normal library upload and scan process and never overwrites an existing file. Allow space for both copies until the move finishes.

## Ask about your library

Describe what you want in your own words. Combine as many details as you like:

- **Something to watch, read or play:** *“A funny film from before 2010 that I haven’t seen, under 100 minutes.”*
- **A person, studio, artist or author:** *“What else do we have with her in it?”*
- **Your own history:** *“Which comedies have I rated four stars or more?”* or *“What am I in the middle of?”*
- **One title:** *“When did it come out, who made it, and how far am I?”*
- **A collection:** *“What’s in Rainy Sundays, and how long would it take to watch?”*

Results cover films, series, videos, books, comics, albums, songs, people and studios. They use the genres, dates and credits stored in your library, so a title with missing details can be left out. [Fill missing library metadata](#fill-missing-library-metadata) first if answers look incomplete.

### Ask about your activity

Ask *“How much did I watch this month compared with last month?”* or *“Which artist did I listen to most this year?”* Totals come from the time Prismedia recorded while you watched, listened and read. Episodes count toward their series and songs toward their artist. You can also ask by genre. A title with several genres counts toward each of them. Marking something watched by hand counts it as finished and adds no time.

You see only your own activity.

## Ask for changes

The assistant can prepare changes for you:

- Mark titles **watched** or **unwatched**. A series or season covers the episodes you have.
- Add titles to **favorites**, or remove them.
- **Rate** titles, or clear a rating.
- Add titles to one of your **collections**, take them out, or create a new collection.
- Correct a **title**, **description** or **release date**, or add and remove **tags** and genres on several titles at once. Only administrators can do this.
- **Request** titles, if your account may request content. They can be new or already tracked as wanted.

Each change appears as a card listing what it will affect. For a longer list, select **Show all titles** to review the full batch. Nothing happens until you select **Approve**, which applies the change with the same permissions as doing it yourself elsewhere in Prismedia. **Decline** drops it. The card keeps its outcome, so reopening the conversation shows what was applied, declined, undone or failed.

Select **Undo** to reverse changes to watched status, favorites and ratings. Prismedia checks for later edits and leaves your playback position alone. Titles that already matched are skipped.

For collections you own, **Undo** removes only the entries added by that card. If the card created a collection, Undo can remove it while it remains private and unchanged. An older card without a record of the exact entries will ask you to review the collection instead. Titles you took out return to their earlier places. A title that a collection's rules include cannot be taken out from chat; change the rules on the collection's page.

A correction shows the old and new values before you approve it. **Undo** restores the earlier details. If someone changed them after you approved, Undo keeps the newer details and changes nothing. A tag created by a correction stays in your library after Undo, without any titles.

### Request something new

Paste a provider link, such as a MusicBrainz release or an AniList page, and ask for it. The assistant looks up that exact record with your enabled metadata plugins and shows a card with the provider's logo, artwork and details. You can also ask by name, such as *“Find Blue Lines by Massive Attack.”*

- **Approve** adds the title and starts the usual search. The card says whether it was requested, already requested or already in your library. Check **Downloads** for progress.
- **Choose options** opens the same record on the request page, where you can pick seasons, volumes or editions.
- For a series, artist or author, say whether you want everything, only what is missing, only new releases, or particular seasons or volumes. Picking seasons or volumes does not follow new releases.

Lookups never need approval. A link works when an enabled plugin supports its site. If a provider is busy, it can return no results, so ask again before assuming a title is not listed.

### Check a series and request missing episodes

Open a series and ask *“Check season 2. Which episodes are missing, and which ones already have work in progress?”* With a tool-capable chat model, the assistant counts visible episodes with a source attached and flags missing sources, conflicting numbers, shared files and attached episodes still marked wanted. A shared file can legitimately contain several episodes.

This check reads local catalog records for up to 5,000 visible episodes per series. It cannot establish that a file plays correctly or identify episodes absent from the catalog. Ask for a separate metadata provider search to look for other episodes.

Administrators also see monitor, acquisition and history checks. Ask *“Prepare a request for the eligible episodes”* or use **Draft a request** on the latest report to fill the message box. You can edit the episode numbers before sending. Preparing a card starts no searches.

- Only wanted episodes without a source, with unambiguous numbering and a confirmed air date through today (UTC), qualify. Ask for specials separately.
- The assistant holds back previously removed items and episodes with recorded activity on the episode, its parent season or the series. That includes paused monitors and past failures.
- An administrator with request permission can approve up to 50 episodes per card. Review the list first. Approval can start searches, monitoring and downloads. **There is no Undo for requests.**

Prismedia rechecks the entire selection before starting. It processes episodes in order and rechecks each remaining episode before requesting it. If it cannot confirm a request, it stops and reports how many were confirmed. Earlier requests can continue. Check **Downloads** before trying again.

### Server settings

Administrators can ask *"How often do my libraries scan?"* or *"Change the scan interval to 90 minutes."* Prismedia returns at most four matching preferences. The model receives their descriptions, current values, defaults and allowed choices. Server paths, account creation and password resets stay in Settings.

Review **Before** and **Proposed** on the card, then select **Approve** or **Decline**. Use **Undo** to restore the previous value. If the setting has changed in the meantime, Prismedia keeps the newer value and you can ask for a fresh preview. Undo restores the preference only. It cannot reverse work already started while the setting was active.

### Other app commands

The assistant can also reach the rest of Prismedia, including libraries, jobs, downloads, requests, playlists, collections, history and, for administrators, users and plugins. Ask in plain words, such as *"Delete the Rainy day collection"*.

It reads what it needs first, then prepares the change as a card that shows the exact request it will send, with the request body available to expand. It can only do what your account can do in the app, and it cannot sign in, set up accounts or change the assistant itself. A change that deletes something is marked **Can't be undone**; app changes like these cannot be undone from the card.

## Find missing content

Administrators can enable **Settings › Assistant › AI cleanup › Find missing content** for all active acquisition monitors. Choose a **Background** model with **Titles and descriptions** permission first. On a shared server, normal download and import rules can affect other users’ libraries.

On the next scheduled retry, Prismedia tries its normal searches first. If nothing qualifies, the model can select one unused search based on catalog names, aliases and numbering, or skip the item. It receives the target details, proposed queries and counts of rejection reasons. The same profiles, blocklist, rate limits and download approval settings apply. For missing episodes, individual searches get the first chance before existing season pack recovery runs.

Paused monitors, adult content, owned files and upgrades are excluded. Interrupted searches and failed transfers go through ordinary acquisition recovery before the next retry. To replace a file you already have, use a separate AI Upgrade plan.

Open **Recent activity** to see the last attempt for up to ten items. Each item gets at most one model check in 24 hours, with a server limit of 25 per UTC day. Turning this off leaves ordinary monitoring running.

## Fill missing library metadata

In **Settings › Assistant**, choose a **Background** model with **Titles and descriptions** access. Turn on **Fill missing library metadata** and confirm once. Adult content needs separate permission and is excluded by default.

The worker waits for scans, imports and Identify jobs to finish. It checks eligible media across the approving administrator’s library, even when Auto Identify is off. It uses your configured Identify plugins and skips items awaiting manual review. You can turn off this monitor independently of series upgrades.

An exact provider ID can confirm a match without a model call. Otherwise the background model must select a result that the catalog evidence also supports. For example, the worker can compare an episode’s indexed subtitles with each candidate synopsis, then check the selected record against the season and episode numbers. Quality and runtime give the model context. They cannot establish identity on their own. Conflicts and uncertain matches leave the item unchanged.

The monitor can send titles, candidate descriptions and technical details to the model. Short subtitle lines require **Dialogue excerpts** permission. The monitor allows up to 25 model calls per UTC day. Plugin lookups are separate. Once caught up, it waits for catalog changes, newly indexed subtitles or a scheduled retry.

### Choose what to fill

Descriptions and content ratings are included. Select any additional fields under **Optional fields and suggestions** before turning on the monitor. On an existing monitor, choose **Review changes** and confirm. Expanding coverage lets the worker revisit items it already checked. Turning a field off stops future fills and keeps earlier additions.

| Optional field | What the worker can add |
| --- | --- |
| Release and air dates | Missing release, premiere, broadcast and publication dates. A year or month stays at its original precision. |
| Cast and crew | Credits on an item with an empty credit list. Each name must match one visible person in the library. The worker skips ambiguous names and never creates people. |
| Episode IDs | A first external ID from an Identify plugin that supports lookup by that ID. The series or season must be visible, the season and episode numbers must match, and another episode cannot already own the ID. Titles, numbering, file locations and existing provider bindings stay intact. |
| Genres and tags | Many plugins return genres as tags. When the list is empty, the worker links each name that matches one existing, visible tag. |
| Studios | One existing studio with a unique matching name, only when the item has no studio. |
| Posters and covers | One image when both slots are empty. The server can request up to three images from public HTTPS hosts, reject flat or unsuitable images and compare decoded dimensions, shape and contrast. Thick black or white borders lower the ranking. The winner is saved as a local JPEG. Images stay out of model requests unless you enable the separate Vision check. |
| Suggest collections | Suggestions for your private manual collections. Each addition needs confirmation. Shared and rule-based collections are excluded. |

The worker skips missing or ambiguous references. It never creates people, tags or studios. It only adds relationships to items that own those fields. It will not change an entire series based on a single episode.

A collection name can match a provider collection, parent title, studio or genre. When a title already has its approved metadata, the worker can use local relationships without another model call. Enabling suggestions does not give the model a list of your collections.

### Identify uncertain videos with Vision

1. In **Settings › Assistant › Connections**, allow **Titles and descriptions** and **Video frames** on the provider you trust with local video stills.
2. Under **Models**, choose an image-capable **Vision** model. Choose a self-hosted provider to keep frames on your network.
3. Under **Fill missing library metadata**, select **Identify uncertain videos with Vision** and confirm. Artwork checks have their own permission.

For example, a file called *Disc 3* might match two episodes. The worker can read a title card, compare the printed title to the plugin results and check how well the indexed subtitles match each synopsis. A matching episode must also have the right season and episode numbers on the full plugin record. The background model must agree. The worker only fills approved missing fields and keeps the existing title.

Prismedia skips this step when existing evidence already identifies a single result. Otherwise it looks for distinct frames near the opening, middle and credits of one local video. Shared files and multiple sources are skipped. Up to five JPEG stills, each at most 640 × 480, go to Vision in one call against the daily allowance. The request leaves out sound, file paths, separate subtitle tracks and plugin guesses. **Stills can contain faces, private information and burned-in subtitles.** Vision is asked to read printed names only.

Open **Monitoring › Metadata** and expand **Video evidence**. Select a timestamp to play the source and check a reading. The server keeps the observations and times in activity and discards the temporary images. The provider may have its own retention policy. Scene details can improve the order of suggestions. Conflicting text, a tie or a title without supporting evidence leaves the video unchanged. If a plugin missed the work, select **Search Identify** under the samples. Confirm the printed title before sharing it with your enabled plugins. An existing review opens without starting a new search.

### Check artwork with Vision

1. In **Settings › Assistant › Connections**, edit the provider you want to use. Allow **Titles and descriptions** and **Artwork thumbnails**.
2. Under **Models**, choose an image-capable **Vision** model. You can use a self-hosted model.
3. Under **Fill missing library metadata**, select **Posters and covers**, then **Check artwork with Vision**. Review and confirm the change.

For each strong automatic match with missing artwork, Prismedia can send one batch of up to three distinct JPEG thumbnails, at most 512 pixels on the longest edge, together with title, aliases, parent title, year and numbering when available. The request counts toward the same daily model limit. This check sends no video frames, audio, dialogue, file paths or original image URLs.

The model reads visible text and flags other editions, watermarks, cropping and placeholders. Prismedia compares the reported title and numbering with the catalog, then picks the highest-ranked candidate that passes. A visual match can be mistaken. Check **Changes** for the reason and use **Undo** if needed. Existing artwork stays in place.

If no candidate passes, the reply is unusable, permission is withdrawn or the model budget runs out, the worker can still add verified text fields. Find the artwork separately under **Needs review**. Compare thumbnails and warnings, then **Preview** and **Add artwork**. Both steps fetch the image again and verify its content without another Vision call. Undoing that decision only removes the image. For ambiguous metadata matches you resolve yourself, inspect the locally ranked artwork in the confirmation preview.

### Review and undo

Open **Assistant › Monitoring › Library metadata**. Search by title or provider across pages.

- **Needs review** shows unresolved choices. Compare candidate years, summaries and matching evidence. A conflicting year or provider ID blocks the choice. Episode lookups also require matching season and episode numbers.
- **Preview** retrieves the selected record from the plugin and shows only the additions still allowed. Check the proposed values and artwork before choosing **Confirm additions**. Confirmation repeats the lookup, including any artwork requests, and stops if the preview has changed. Neither step asks the model to choose again.
- **Review collection** lets you preview a suggested destination. **Add to collection** appends the item without changing existing members.
- **Dismiss** removes a suggestion from the queue. You can reopen it from **All activity** while the review is current. **Check again** requests a fresh assessment under your existing permissions and daily model limit. Use this for older unresolved entries that have no saved choices.
- **Changes** shows exactly what was added. Expand a match for a preview of any artwork still attached. **Undo** removes all additions from that match and excludes the item from future automatic fills. People, tags and studios remain in your library. Undoing a collection addition removes just that membership.

If an added value was edited, locked or used for a provider binding, or the artwork changed, the whole match stays in place. Existing approvals continue to cover only the fields previously selected.

## AI Upgrade

If you already use Chat, open **Acquisition › Set up AI Upgrade** on a series or go to **Settings › Assistant**. Choose **Use Chat model** to copy your current Chat model and connection into Background. The two choices are independent after setup. This can resume previously approved plans. New series still need approval.

You can choose a different background model under **Settings › Assistant › Models › Background**. The connection must be enabled and allow **Titles and descriptions**. Select **Review series** to return to the series, or open the **AI Upgrade** tab on any series as an administrator.

Open that tab or ask the assistant to set up AI Upgrade. Describe your preferences in your own words, for example *“Keep the original framing for each season. Prefer English dialogue and skip heavily smoothed transfers.”* The worker includes your standing request whenever it asks the model to choose among releases. Existing acquisition rules still apply. A prompt guides selection and cannot guarantee a language or edit.

Expand the episode count to review the local assessment. Changing the target or the download permissions updates the estimate. The preview uses stored probe data, numbering, source ownership and acquisition history. It does not start downloads, search indexers or call a model. In chat, you can ask for the same assessment. The chat model receives a summary of the evidence.

Select **Enable AI Upgrade** to authorize automatic searches, downloads and verified replacements. **Automatic** compares releases with the current copy without imposing a target resolution. The request takes priority over a general preference for better quality. A same-resolution improvement can qualify, but a measured downgrade cannot. The worker keeps the current copy when a successful search finds no clear improvement. After reviewing the eligible episodes it waits for new catalog entries. Editing the plan starts a new pass.

Use **Options** for a fixed quality target, literal release filters or separate permission to request missing, aired episodes marked wanted. Missing requests use ordinary acquisition rules. Existing plans keep their original limits. Pause or edit a plan on its series.

### Reading an assessment

Use **Assess series** on an existing plan to check the current catalog without changing the schedule. Filter to the proposed searches, missing episodes or flagged records. A flag can accompany a proposed search. Estimates can change as new episodes appear or active transfers finish.

The assessment flags runtime differences over 20% from the season median, missing audio information and language tags missing from an episode but present on at least three quarters of its peers. These comparisons need at least four measured episodes. Track labels alone cannot confirm speech.

With a fixed target, **Also check unusually low-bitrate copies** lets the worker look for better releases at the target resolution. This is off by default. It compares at least four video tracks from the same season with matching dimensions, codec and frame rate. Only video bitrates below 45% of the group median qualify. Total file bitrate is excluded. Conflicting evidence, previously upgraded or restored copies and files above the target stay outside this option. The worker rechecks eligibility before installation. A low bitrate can reflect an easy scene to encode, so a replacement still needs to pass the acquisition profile and local quality checks.

Automatic can also accept a new embedded subtitle track when the original had no subtitles, all five decoded picture and motion samples match exactly, and at least three distinct timed lines span half the episode or more. This check does not verify translations. Audio, timing and other safeguards still apply.

The worker considers one eligible episode per pass. It retries failed searches and unresolved fixed targets daily and checks sooner after a handoff. The model receives the series title, numbering, source details, your request and up to five qualifying release descriptions. Provider charges may apply. Empty shortlists and caught-up series use no model tokens. New episodes in the local catalog wake a caught-up plan.

### AI Upgrade signals

In **Settings › Assistant › AI Upgrade signals**, administrators choose which measurements guide release selection for all approved series on the server. Dialogue balance, video bitrate, episode runtime and audio language tags start on. Each switch removes that signal’s instructions and measured evidence from future ranking requests. The local catalog preview, search permissions and required file checks still apply.

**Dialogue balance** samples seven 12-second passages on the default soundtrack of the episode being searched. A local voice detector identifies speech. The worker compares typical speech passages with louder passages containing little speech. A gap of 8 dB or more flags possible quiet dialogue. The model receives only the measurement and interpretation. Turning this off skips the balance check on both the current copy and proposed replacements.

The check measures the whole mix. Music, effects and intentional dramatic changes can all affect the result. It cannot isolate a voice under music. During verification, the worker compares matching moments in both copies. It holds a replacement if the gap reaches at least 8 dB, grows by at least 4 dB and the typical relative level of speech also falls by at least 4 dB. Too little matched speech or other sound leaves the check inconclusive. A smaller gap alone never authorizes a replacement.

### Review, file checks and restore

**Assistant › Monitoring › Series upgrades** lists existing plans. Filter by activity or title, expand a series and open **Changes & trash** to see the evidence. **Manage on series** opens the AI Upgrade tab, where you can restore one original for 30 days. If the model is unavailable or AI is off, use **Settings › Assistant › Episode trash**. Restore requires unchanged files and exclusive ownership. Restored episodes are excluded from future automatic upgrades.

The worker checks the container, runtime, subtitle availability and measured resolution, decodes the candidate and verifies file hashes. It compares five timed scenes for framing, motion, visible detail and compression or interlacing patterns. Except for the matching-picture subtitle case above, at least three scenes must show a measurable gain in edge detail over a resized original. It compares primary audio timing at three points and checks for lost language tags or channels. A held replacement leaves both files available for review in Downloads. These samples can flag likely upscales and changes in the cut but cannot certify a master or prove lip sync.

Select **Compare picture & sound** on a change to inspect up to five matching frame pairs. Enlarge a frame and switch between copies to check cropping or detail. If soundtrack checks ran, switch between the same moment in up to three pairs of 12-second mono clips. These clips help you compare speech and timing. Use normal playback to judge surround sound and fidelity.

Prismedia verifies both file hashes before decoding, so large files can take a while. Comparisons run locally, one at a time, for up to 30 days after installation or creation of a held review. Both files must still be available and unchanged. No frames or audio leave the server for a provider.

For optional spoken-language checks, configure the worker with a local multilingual whisper.cpp model at `PRISMEDIA_WHISPER_MODEL` and the CLI at `PRISMEDIA_WHISPER_PATH` (default `whisper-cli`). Supply both in the worker environment and restart it. No model is downloaded automatically. When configured, at least two confident detections on the candidate’s default soundtrack must agree with its label. Inconclusive checks hold the replacement. Without a language model the report marks spoken language as unverified. Media samples stay local and are removed after the check.

Recovery copies stay beside the original source under a private backup suffix, independently of ordinary recycle-bin settings. Allow space for both files.

## Find a moment

Describe what happens or quote what someone says. The assistant ranks matching episodes, films and videos:

- **Strong match** means several kinds of evidence agree, such as dialogue and the episode overview.
- **Likely** means one kind of evidence matches clearly.
- **Possible** means only weak or indirect evidence, such as a title, was found.

Select a timestamp to play from that line, or **Play from** to start a few seconds before the first matching line. Numbered citations in an answer link to the sources listed beneath it. A citation marked **unverified** referred to evidence that Prismedia never recorded, so do not rely on it.

### What can be searched

Dialogue comes from subtitle tracks that Prismedia already has: embedded tracks, sidecar files and downloaded subtitles. New and changed tracks are indexed in the background, usually within ten minutes. **Settings › Assistant** shows how many tracks are searchable. Videos without subtitles can still be found by title and overview.

### Check a scene

On a playable result, administrators can select **Inspect scene** or **Inspect sample frames**. Review the Vision connection and model before choosing **Send frames**. Prismedia sends up to three stills around a timed result, or samples the video at 20%, 50% and 80% when there is no timestamp. The Vision model needs metadata and video frame access. A changed file or connection requires a fresh check. Select a time in the observations to check it yourself. Sampling can miss a scene and does not change the library or the ranking.

For optional local speech recognition, set `PRISMEDIA_ASSISTANT_TRANSCRIBE=true`, `PRISMEDIA_WHISPER_MODEL` and, if needed, `PRISMEDIA_WHISPER_PATH` on the process running assistant tasks. Restart after configuring. When the assistant checks a specific time with no indexed dialogue, it can transcribe up to one minute of the first audio track locally. This requires transcript sharing permission. Audio stays local. Approximate text can be sent to the chat model and retained in conversation history. This does not index the entire soundtrack.

### Episodes you do not have

When nothing in your library matches a series well, and your account may request content, the assistant can check the series' metadata provider for episodes you are missing. These appear separately as **Not in your library**, with the provider's summary. **Request** searches for a missing episode that Prismedia already tracks as wanted; **Request season** opens the season in Request so you can choose what to add. The series must be identified with a metadata plugin that lists episodes. Some providers list episodes without summaries, which leaves only titles to match.

## Connect a model

Without a model, the assistant answers with direct dialogue search, which works well for quoted lines. A language model lets it interpret a description, search with related words (sick → fever, Nurse Joy), and explain its answer.

Administrators connect a provider in **Settings › Assistant**, then choose a model for each kind of work.

### Connections

| Type | Use it for |
| --- | --- |
| **ChatGPT** | Connect an eligible personal ChatGPT plan without an API key. Only the administrator who connects it can use its models. |
| **OpenRouter** | Hundreds of hosted models with one account. Select **Connect OpenRouter** and approve the key on OpenRouter; no key is pasted. When Prismedia is opened over plain HTTP on a LAN address, OpenRouter shows a code instead of returning to Prismedia: paste it into **Code**. You can also paste an existing OpenRouter key with **Add connection**. |
| **OpenAI-compatible** | Local servers such as Ollama, llama.cpp, LM Studio and vLLM, or hosted services such as OpenAI. Enter the base URL of the API, for example `http://localhost:11434/v1` for Ollama. |
| **Anthropic** | The Anthropic API. The endpoint is optional. |

**Test** reads the provider's model list, which sends no library data and costs nothing. An OpenRouter connection also shows what the key has spent and how much of its limit is left. **Sign in again** replaces a revoked or expired key.

### Use your ChatGPT plan

Use this connection on a local installation you control. Prismedia uses [OpenAI’s browser sign-in](https://developers.openai.com/siwc/token-sharing-open-source/sign-in) and keeps the credentials encrypted in the server’s private data directory. Keep this directory and the server’s protection keys private. You do not need to copy a token or install Codex.

1. Open **Settings › Assistant** over HTTPS, including through a reverse proxy such as Traefik. Keep the original host and forward the HTTPS scheme. For a local installation, you can also open `http://localhost:8008` on the computer running Prismedia.
2. Select **Continue with ChatGPT**. Confirm personal use and choose what to share. Prompts, recent conversation history and relevant library details go to OpenAI. Dialogue excerpts, artwork and video stills have separate controls.
3. On HTTPS, select **Open ChatGPT sign-in**. After approval, OpenAI returns to an address on `127.0.0.1` on your device. The page may be unreachable. Copy the entire address from that tab, paste it only into **Return address** in the original Settings tab and choose **Finish sign-in**. It works once and expires eight minutes after you start. On localhost, the browser returns automatically. Choose a model under **Chat** and select **Save**.
4. To keep the server’s existing Chat default for other people, leave that setting alone and choose your personal model in the assistant’s model menu. Personal models never appear in another user’s menu.

**Sharing** lets administrators enable background work with their own ChatGPT plan. Tasks and monitors can change files and metadata in shared libraries. Other users, including other administrators, cannot use your connection. Quick tasks can use the chat model. Select **AI Upgrade** for approved monitors and **Vision** for image checks. A task you start in chat can finish after you close the tab.

ChatGPT manages reply length. Each conversation shows reported tokens, including retries. Dollar estimates cover separately priced providers. Plan requests may use your allowance or available credits. If a plan limit stops a request, check [ChatGPT usage](https://chatgpt.com/settings/usage), select **Resume** on the connection when ready and retry the message. Prismedia does not switch providers or retry the failed message automatically.

**Sign out** disables the connection, requests revocation and clears local tokens. Saved conversations and the account registration remain so you can sign in again. If OpenAI could not confirm revocation, disconnect the app in ChatGPT settings.

### Models

Each kind of work has its own model, provider, reasoning effort and longest reply:

| Work | Needs |
| --- | --- |
| **Chat** | Tool calling. This is the model that answers questions. |
| **Quick tasks** | Nothing extra. Uses the chat model when none is chosen. |
| **Background** | Metadata permission. This role has no fallback. |
| **Vision** | Optional video identification and artwork checks. Grant access separately for each. |

**Chat menu**, under the Chat model, lists the models people can choose in a conversation. The Chat model is always offered and is the default. Add up to twelve more. Each must support tool calling.

The model list shows only models that can do that work, with what each can do, its context size and its price per million input and output tokens. A connection that omits capability data can still offer models marked **Tools unverified**. Choose one that supports tool calling for chat. **Reasoning effort** lists only the efforts the chosen model accepts. Prismedia never falls back to a different provider on its own.

## Memory and notifications

Open **Memory** beside Tasks. Write preferences such as “avoid spoilers” or “recommend movies under two hours”. **Remember…** on one of your messages lets you edit the proposed note before saving. No conversation is automatically added to memory. Select **Clear notes**, then **Save** to forget them. This leaves your conversation history alone.

Your server encrypts notes per account. Each chat model you use receives your chat notes when you send a message. Administrators have a second field for AI Upgrade. Only that field goes to the background model when it ranks replacement candidates for plans you approved. Instructions on a particular series take priority. Clearing notes affects future requests and cannot retract content already shared with a provider.

The notification bell links to the last day of assistant work and outstanding decisions. Turn off **Assistant activity in Notifications** in Memory to hide this summary. Reading it uses no model calls.

## Usage and limits

Administrators can open **Settings → Assistant → Usage and limits** for household totals and a monthly breakdown by connection, model and role. Counting starts when the server receives this feature. Each model invocation counts, including retries and subsequent tool rounds. Day and month boundaries use UTC. Background and Vision calls share the automation allowance.

Leave a limit blank for unlimited use, or enter zero to stop new calls in that category. API dollar limits use estimated costs from reported tokens and known prices. They stop new API calls once the threshold is reached and block API models with unknown prices, including local servers. Requests already running, missing token reports, discounts and additional charges can make the bill differ. Use the provider's own controls for a hard spending limit. ChatGPT plan calls count toward call limits separately from API costs. Reaching a limit never switches connections.

## Privacy

For an administrator’s series check, the chat model can receive episode titles, source counts and activity summaries, including monitor status and the last acquisition event.

Each provider receives only the data categories ticked for it:

- **Titles and descriptions** — required for the provider to answer at all. This includes stored details such as cast and genres, and the asking person's own progress, ratings, favorites and activity totals when a question needs them.
- **Dialogue excerpts** — the short subtitle lines that a search found. When this is off, the model sees where a match is but not the words.
- **Chat attachments** allows you to share a resized image or text excerpt. Each file starts with sharing off. Switching models clears your selection.
- **Artwork thumbnails** permits the Vision model to receive small plugin posters and covers when you approve artwork checks.
- **Video frames** permits up to five local stills per approved video identification check.
- **Audio clips** are reserved for later releases and are not sent in 4.0.

Prismedia excludes internal media paths, server credentials and titles that the asking account cannot open. Review your own messages, notes and attachments for sensitive information before sending. The assistant treats subtitles, metadata, plugin responses and attachments as untrusted content. Check the details of any action before you approve it. Each run is limited in model calls, tool calls, tokens and time.

## Behind a reverse proxy

If your proxy limits request sizes, allow at least 8 MiB per upload request under `/api/assistant/attachments/`. Large files use multiple requests.

Replies stream over server-sent events. Prismedia sends `X-Accel-Buffering: no` so nginx does not buffer them. If replies only appear when they are complete, turn off response buffering for `/api/assistant/` in your proxy.
