---
sidebar_position: 5
title: Requests
description: Set up metadata sources, indexers, download clients, and library destinations; then search, review, and follow a media request through import.
---

# Requests

Use **Request** to add something you want to your library before its files are on disk. Search a
metadata source, review the title and edition, and choose where it should go. Prismedia searches your
configured indexers, sends a suitable release to your download client, and follows the transfer through import.

You need an administrator account or permission to request content. Administrators can grant request
access to household members; members can request into their accessible libraries. Acquisition settings,
plugins, and operational request activity remain administrator workspaces.

<DocScreenshot src="/img/screenshots/requests.webp" alt="Book search results in Request, with the title field and provider above the covers." width={2560} height={1920} />

## Before you search

An administrator sets up these three pieces before household members start requesting:

1. Install and enable a metadata plugin that declares Search and Lookup ID support for the kind you want.
2. Configure an acquisition profile and indexer/download-client settings under
   **Settings → Acquisition**.
3. Add an enabled library root that scans the matching medium: books, videos, or audio.

| Piece | What it answers |
| --- | --- |
| Metadata plugin | Which title, edition, season, or album do you mean? |
| Indexer | Which downloadable releases are available? |
| Download client | Which service transfers the selected release? |
| Acquisition profile | Which release rules, destination, naming template, and import method should Prismedia use? |
| Watched library root | Where should the finished files live and how should they be scanned? |

Indexers and metadata sources have different jobs. Finding a title does not mean a suitable release is
available. Supported connections include Prowlarr, Torznab, and Newznab indexers, with qBittorrent,
Transmission, and SABnzbd download clients. Configure the connections you already use under
**Settings → Acquisition**, then choose them in a profile that targets the appropriate library.

### Books and comics through Soulseek

An existing slskd server can serve as both a **Soulseek (slskd)** indexer and download client.
Configure both entries, including the download directory visible to Prismedia, and test that slskd
has a connected Soulseek session. Choose the ebook or audiobook rendition when requesting a book.

- EPUB and PDF books are separate choices, including alternate formats in the same peer folder.
- CBZ and ZIP comics are selected one archive at a time, retaining issue and chapter labels.
- M4B audiobooks are separate file choices. MP3 and M4A chapter files are grouped within their exact
  peer folder and format; alternate encodings are separate choices.

Publication searches exclude cover images and formats the publication importer cannot read.
Review the title, author, language, and completeness of a peer's release before downloading.
Profile matching and import verification still apply; a peer filename alone cannot establish an
edition or a complete audiobook. Music searches retain their album and track behavior.

Book profile filenames must end with `.{ext}`, for example `{Author}/{Title}/{Title}.{ext}`.
This preserves the selected EPUB or PDF extension. An existing invalid template fails before new files
are placed; correct the profile and retry the import. If an earlier import already placed files,
Prismedia retains its recovery evidence and explains why cancellation is blocked.

Keep download staging outside your watched roots. If the download client and Prismedia use different
paths for the same files, follow the [download-path example](../getting-started/organize-folders.md#an-example-with-a-separate-download-client).

Plugins own their search schema. A TV source can ask for series title and year, while a book source can
ask for title and author. Prismedia renders those declared fields instead of forcing every medium through
one generic text query.

## Make a request

In **Discover**:

1. Choose a content kind.
2. Choose one of the enabled plugins that supports that kind.
3. Fill in the plugin's search fields and run the search.
4. Open a result to review its canonical metadata proposal.

For example, to request a film, choose **Movies**, select a metadata source, and search by title.
Check the year and artwork in the result before continuing. This avoids requesting a remake or a
different title with the same name.

The review is the same proposal-oriented experience used by Identify. It shows the metadata, artwork,
relationships, and structural children the plugin supplied. Container results expose independently
requestable children, so you can choose seasons, books, or albums instead of accepting an opaque
all-or-nothing request.

Before committing, choose a compatible library root and acquisition profile. These choices appear beside
the metadata review. Administrators can choose a compatible external provider under **Fulfillment**; its
own library and quality options appear in that same pane. Choosing **Request** saves the reviewed
selection and opens the normal Entity page.

Prismedia-managed container requests use the
same medium-neutral policies everywhere: **All current and future**, **Missing now**, **Future only**, or
**Manual selection**. The shared child picker applies them to seasons, books, albums, and future Entity
hierarchies; the selected policy also controls whether newly discovered direct children begin acquisition.

<DocScreenshot src="/img/screenshots/request-detail.webp" alt="Request review with a quality profile, destination library, and proposed book metadata." width={2560} height={1920} caption="Review the match and choose a quality profile and import destination before choosing Request." />

### NSFW visibility

Discover follows the app-wide NSFW preference. When NSFW content is hidden, Prismedia excludes plugins
marked NSFW and asks the selected provider to omit adult results.

## What happens after Request

Requesting content creates real fileless Entities immediately:

- A leaf such as a movie, book, episode, or album appears in its normal library grid as **Wanted**.
- A container such as a series, author, or artist is monitored, and the selected children are created
  beneath it using the same Entity hierarchy as on-disk content.
- Each acquisition keeps the target Entity ID, persistent plugin identity, profile, and import root.
- When import completes, Prismedia materializes the files onto that same Entity immediately; it does not
  wait for a later full-library scan to make the content ready.

The Entity's normal detail page is the management surface after commit. Its Acquisition section shows
monitoring, release search, active transfer/import state, retry controls, and file-management actions.
Externally managed items use the **External library** tab instead: it identifies the provider and
shows request progress while that application manages acquisition and file organization.

An unknown release date no longer blocks a search. Prismedia checks the milestone selected in
your profile, accepts a digital date for streaming or vice versa, then checks the general release
date. A known future date or a delay you set can still postpone a search. If an upcoming episode
prevents a season pack search, Prismedia can search for the other episodes individually.

## Request workspace

On the web, open **Request → Browse** to find a title. Administrators can switch to **Activity**
to filter loaded entries by title, source, or status.

Administrators can open **Calendar** on the web or **Manage → Calendar** on iPhone, Duo and iPad
to see requests alongside monitored titles. Choose **Month** or **Week** to explore a date,
or **Upcoming** for the next 30 days. Search by title or series and narrow the list by media type
or release milestone. If only the month or year is known, the release appears separately until
a specific day is confirmed.

A release date tells you when a title is expected. **In library** means Prismedia has a source
file for the title or one of its children. Open a title to see its details, or open the request
to check download progress. For eligible requests, choose **Monitor** to start tracking the title.

In **Downloads**, use **Active** to follow transfers or **Attention** to find work that needs a
decision. Select a download to see progress, files, and history. When a request needs a release,
select candidates for comparison and check their quality, size, and availability before choosing
one. If an import fails, correct the reported problem and use **Retry import** when available
to try the downloaded files again.

For a blocked import, open **Choose files to import** and check the downloaded paths.
Use **Unassigned only** to find gaps. A double episode can use the same video twice,
but each music track needs its own file. Leave missing items unassigned. Switch back
to the full list and verify the matches before choosing **Accept and import**.
**Reject and search again** removes the download and blocks that release.

On iPhone, Duo, and iPad, open **Manage → Request → Discover**. Administrators can also use
**Downloads** to review transfers and choose releases, **Missing** to find monitored titles
without files, **Cutoff Unmet** to review possible upgrades, and **History** to trace earlier
actions. For a held import, open the download and choose **Review Files** to match
the media. Open **Request Options** to reach the web manager.

## Removing or unmonitoring

Removing a wanted item tears down its in-flight acquisition before deleting the fileless Entity.
Unmonitoring is authoritative at any level of the Entity hierarchy: Prismedia stops and removes active
downloads, clears queued and pending/review/failed acquisition work, removes fileless descendants, and
clears Wanted state from the source-backed Entities it retains. Turning off one child also prevents an
All/Future parent from silently adding that child back. Verified on-disk files are removed only through an
explicit **Delete files** action.

## When a request does not become playable

| What you see | What to check |
| --- | --- |
| Request is unavailable | Check the account's request permission and accessible libraries. |
| No metadata source for a media type | Enable a plugin that supports Search and Lookup ID for that kind. |
| The title is found, but there is no compatible destination | Check the enabled root's scan type and the acquisition profile's destination. |
| The item stays Wanted | Check release availability and the profile's quality and matching rules. A metadata match alone does not supply a file. |
| Download finishes, but import cannot find its files | Check the reported download path, Docker mounts, remote path mapping, and permissions. |
| Import is waiting for review | Open the item's acquisition section and inspect the proposed file matches before continuing. |

For existing files, start with [Your First Library & Scan](../getting-started/first-library.md).
Requesting is for acquisition; it is not required to catalog media you already have.
