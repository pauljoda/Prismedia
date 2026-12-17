---
sidebar_position: 7
title: Jobs & Operations
description: Read worker status, execution lanes, waiting workflows, and failures; run scans and diagnose background work in Prismedia.
---

# Jobs & Operations

## Needs attention

Administrators can open **Needs attention** from **Operate**, or from **More** on mobile web. In the iPhone and iPad app, select **Attention** in **Operate**. Opening the overview and choosing **Refresh** are read-only. They check library folders and saved work without starting a scan, retrying a download or changing metadata.

| Section | What to look for | Next step |
| --- | --- | --- |
| Storage | A library is unreachable, looks empty or has missing files from a paused scan. | **Inspect library** highlights it in Settings. Check the drive and any nested mounts before retrying. |
| Pending reviews | An identification has a suggested match or an error, a download failed, or an import needs a decision. | Choose **Review next** for the oldest pending match, select a specific preview, or open the affected download. |
| Organization | Items on disk still need organizing, photos lack tags, or groups may contain duplicate photos. | Open the filtered results in Search to [edit selected items](./browsing.md#edit-several-library-items) or compare the photos in Photos Review. |

Choose **Libraries** to filter watched folders by name, path or provider. **Inspect library** highlights a specific folder, where its warning stays visible alongside the scan settings.

The same item can appear in multiple groups. Storage warnings are grouped by library. Refresh checks the top of each library folder and reads the last scan’s findings. Only a scan can detect a missing subfolder.

Return to the overview after resolving an item to see the remaining work. If one check fails, the other checks remain available. Choose **Try again** to refresh them.

### Recover a missing folder

If an indexed subfolder loses all the media a scanner previously saw there, an ordinary scan can pause before removing catalog entries. A marker file left in the folder does not count as media. The affected scan waits to reconcile changes, including additions, while the files are missing. Other libraries can continue scanning.

1. Reconnect the drive or network share. Check **Files** for the missing folder and its contents.
2. For **Scan paused**, choose **Retry scan**. This requests a routine scan with the same protection. If a scan is pending, check **Jobs** for its result. For an unavailable or empty library, restore access and allow the next scheduled scan to run.
3. Choose **Refresh** when the scan finishes. The count covers distinct missing paths still protected. If only some files returned, the rest stay protected.

If you removed the files intentionally outside Prismedia, first verify every mount in the library. **Full rescan** in Settings or **Rescan** on the library root in Files can remove all still-missing entries, including those outside the affected folder. The warning count reflects the last scan and can change before the rescan runs.

The check cannot identify every storage failure. Individual files disappearing among other media in the same folder can still look like ordinary removals. Keep backups of both the media and the database.

## Jobs

Open **Operate → Jobs** as an administrator. Start with the worker status on the web. Queue totals cover the server, while search and filters narrow the latest 200 visible runs. A busy queue can have more items than the list shows.

| On the web | What to look for |
| --- | --- |
| **Recent runs** | Search for a title or job type and filter by status. Select a run for progress, timing and the latest message. |
| **Workflows** | Expand a workflow to see its steps and find out what is holding it up. |
| **Failures** | Review similar errors together. Open the affected item when available. |
| **Activity** | Check the last day of activity and review recent runs by job type. |

On iPhone, Duo and iPad, **Activity** opens the searchable list. Tap a run to inspect it. Use **Workflows** to follow a sequence of steps and **Tools** to start work.

A request waiting for release review and an Identify proposal waiting for approval are expected pauses. Increasing worker concurrency will not approve either one.

## Job notifications

Use the bell on the web to review recent failures and significant completions. Choose a notification to inspect the run. Marking it read leaves the server's failure record intact.

In the native app, **Jobs → Alerts** collects changes observed while Jobs is open. Both clients flag failures and milestones such as completed scans and imports when they see an active run finish. Routine work like generating a preview finishes quietly. These are in-app updates for the current session. Use the run list for work you missed while away.

## Run a scan

Choose **Run job** on the web or **Tools** in the native app. Check the scope before confirming. Starting a new scan runs the selected scan across the library, even when you start from a failed run.

You can also start from **Settings → Watched Libraries** or use **Files** to rescan a particular location. A newly added root scans its enabled media types automatically.

Scans discover files and schedule related work such as probes, artwork, previews, subtitles, and metadata. The library can become usable while heavier background generation continues. See [Your First Library & Scan](../getting-started/first-library.md).

## When work fails

Read the run's message and the relevant container log excerpt. Common causes include:

- A source path that no longer exists or cannot be read.
- A read-only destination for an import or file operation.
- Full storage under `/data`.
- A provider or download-client connection error.
- A damaged or unsupported media file.

Fix the cause before retrying. Cancelling work stops that workflow; it does not repair a failing service or make a missing file available.

## When nothing moves

1. Check the worker status at the top of the page.
2. Select the active or queued run and read its current message.
3. Check whether the workflow is actually waiting for review.
4. Read the container logs:

   ```bash
   docker compose logs --tail 200 prismedia
   ```

If the worker stopped unexpectedly, a container restart can let it recover expired leases. Persistent failures need their underlying cause resolved. See [Troubleshooting](../advanced/troubleshooting.md).

## Background work and storage

Scans and media generation share worker and storage capacity. Higher concurrency increases demand on the CPU and disks; start conservatively and inspect the running work before raising it.

Generated assets live under `/data`, including thumbnails, playback renditions, waveforms, subtitle tracks, and plugin artwork. **Settings → Transcode Cache** manages prepared video storage, and **Settings → Diagnostics** provides focused maintenance actions. Your source media remains in its own mounted folders.
