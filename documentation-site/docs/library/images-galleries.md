---
sidebar_position: 3
title: Images & Galleries
description: How image files become loose images and nested galleries.
---

# Images & Galleries

When a watched root has **Images** enabled, the scanner groups image files by folder: loose files at the root stay standalone, and folders of images become galleries.

## Supported image extensions

Still images:

```text
.jpg  .jpeg  .png  .gif  .webp  .bmp  .tiff  .tif  .heic  .avif  .svg  .ico  .tga  .psd
```

Galleries may also contain **web-style animated clips**, which are treated as gallery items rather than standalone videos:

```text
.webm  .mp4  .m4v  .mkv  .mov  .avi  .wmv  .flv
```

Animated items play inline in the gallery feed and in the lightbox.

## Loose images vs galleries

- An image **directly at the root** stays a standalone **Image**.
- A **folder** of images becomes a **Gallery** containing those images.
- Folders nest: a gallery inside a gallery folder becomes a child gallery.

## Folder layout → entity

```text
/media/images/
├── sunset.jpg                       → Image  (loose at root)
├── skyline.png                      → Image  (loose at root)
│
├── Iceland 2023/
│   ├── 001.jpg                      → Gallery "Iceland 2023" › image
│   ├── 002.jpg                      → Gallery "Iceland 2023" › image
│   ├── clip.mp4                     → Gallery "Iceland 2023" › animated item
│   └── Day Two/
│       ├── 010.jpg                  → child Gallery "Day Two" › image
│       └── 011.jpg                  → child Gallery "Day Two" › image
│
└── One Off/
    └── single.jpg                   → Image (loose) — the folder is collapsed
```

## Single-image folders are collapsed

If a folder holds **just one image** and nothing else, Prismedia does **not** create a one-item gallery. Instead the image is shown directly under the nearest parent gallery, or as a loose image when there is no parent. This avoids the single-image "gallery" artifact some downloaders produce. Existing libraries clean themselves up on the next scan. Galleries explicitly imported through a URL executor keep their container, including when they contain one image.

## Browsing

Galleries and images browse as **Grid**, **List**, or **Feed** (a single full-width column where each item shows at its real shape and animated items play inline). Tapping an item opens the universal lightbox. See [Browsing the Library](../using/browsing.md) and [Playback & Reading](../using/playback.md#image-lightbox).

## When and where photos were taken

Prismedia reads the capture date, camera, lens, exposure, and location stored in photos and short clips, and shows them in the **Photo** section of an item's details. It never changes the files.

- **Taken** is the local time where the photo was taken, with its UTC offset when the file records one.
- **File date** replaces it when the file has no capture date, as with screenshots and edited copies.

Browse photos by the day they were taken on the [Photos page](../using/browsing.md#photos), or sort Images by **Date taken**. Reading follows the **Technical metadata** setting. Photos already in the library are read in the background after upgrading, and a photo is read again when its file changes.

## Metadata

Images and galleries carry ratings, tags, people, studios, links, and artwork that you set in the app or apply through [Identify](../using/identify.md). There is no image sidecar format; apart from what is stored in the photo itself, metadata comes from your edits and providers.
