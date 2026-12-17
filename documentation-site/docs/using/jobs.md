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

## Job Control

Open **Jobs** to see what the server is doing. The page is titled **Job Control** and separates work that is actively running from workflows waiting for a decision or an external event.

<DocScreenshot src="/img/screenshots/jobs.webp" alt="Job Control with worker status, active execution lanes, and workflows waiting for review." width={2430} height={1920} />

## Read the status first

The top of the page shows whether the worker is online, along with running, queued, waiting, and failed counts.

| Section | What it means | What to do |
| --- | --- | --- |
| **Active execution lanes** | Work running now, or queued for a worker or shared resource. | Expand a lane to inspect its steps and current message. |
| **Waiting workflows** | A workflow needs review or an external event, such as a completed download. It is not holding an active worker lane. | Read the waiting reason and open the related item to review or continue it. |
| **Recent lanes** | Recently completed or failed work. | Open a failure and read its error before retrying. |

A request waiting for release review and an Identify proposal waiting for approval are expected pauses. Increasing worker concurrency will not approve either one.

## Run a scan

Under **Administrative work**, choose the medium in **Scans**: Videos, Images, Books, Comics, or Audio. The maintenance actions can refresh collections or check monitored items.

You can also start from **Settings → Watched Libraries** or use **Files** to rescan a particular location. A newly added root scans its enabled media types automatically.

Scans discover files and schedule related work such as probes, artwork, previews, subtitles, and metadata. The library can become usable while heavier background generation continues. See [Your First Library & Scan](../getting-started/first-library.md).

## When work fails

Read the lane's message and the relevant container log excerpt. Common causes include:

- A source path that no longer exists or cannot be read.
- A read-only destination for an import or file operation.
- Full storage under `/data`.
- A provider or download-client connection error.
- A damaged or unsupported media file.

Fix the cause before retrying. Cancelling work stops that workflow; it does not repair a failing service or make a missing file available.

## When nothing moves

1. Check the worker status at the top of the page.
2. Expand the active or queued lane and read its current message.
3. Check whether the workflow is actually waiting for review.
4. Read the container logs:

   ```bash
   docker compose logs --tail 200 prismedia
   ```

If the worker stopped unexpectedly, a container restart can let it recover expired leases. Persistent failures need their underlying cause resolved. See [Troubleshooting](../advanced/troubleshooting.md).

## Background work and storage

Scans and media generation share worker and storage capacity. Higher concurrency increases demand on the CPU and disks; start conservatively and inspect the running work before raising it.

Generated assets live under `/data`, including thumbnails, playback renditions, waveforms, subtitle tracks, and plugin artwork. **Settings → Transcode Cache** manages prepared video storage, and **Settings → Diagnostics** provides focused maintenance actions. Your source media remains in its own mounted folders.
