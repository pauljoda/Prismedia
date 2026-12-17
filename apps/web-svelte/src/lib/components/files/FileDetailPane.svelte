<script lang="ts">
  import { Badge, Button, DropdownMenu, buttonVariants } from "@prismedia/ui-svelte";
  import {
    ArrowLeft,
    ChevronRight,
    Ellipsis,
    Folder,
    FolderInput,
    FolderUp,
    HardDrive,
    Download,
    Info,
    FolderPlus,
    Pencil,
    RefreshCw,
    ScanLine,
    ShieldOff,
    Trash2,
    Upload,
    Undo2,
  } from "@lucide/svelte";
  import { ENTITY_KIND, FILE_ENTRY_KIND } from "$lib/api/generated/codes";
  import type { FileDetail } from "$lib/api/files";
  import { fileContentUrl } from "$lib/api/files";
  import type { FileActionId } from "$lib/files/file-actions";
  import EntityGrid from "$lib/components/entities/EntityGrid.svelte";
  import EntityThumbnail from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import MetadataCard from "$lib/components/MetadataCard.svelte";
  import { entityReferenceToThumbnailCard } from "$lib/entities/entity-thumbnail";

  import FolderContents from "./FolderContents.svelte";
  import { formatFileSize, type FileTreeNodeMeta } from "$lib/files/file-tree-state";

  interface Props {
    entries?: FileTreeNodeMeta[];
    ancestors?: FileTreeNodeMeta[];
    onOpen?: (treePath: string) => void;
    onBulk?: (action: FileActionId, selection: FileTreeNodeMeta[]) => void;
    detail: FileDetail | null;
    loading?: boolean;
    mobile?: boolean;
    downloadBusy?: boolean;
    isReadOnly?: boolean;
    onBack?: () => void;
    onRefresh?: () => void;
    onAction?: (action: FileActionId) => void;
    onUploadFiles?: (files: FileList | null) => void;
    onUploadFolder?: (files: FileList | null) => void;
    onExternalDrop?: (dataTransfer: DataTransfer | null) => void;
  }

  let {
    detail, entries = [], ancestors = [], onOpen, onBulk,
    loading = false,
    mobile = false,
    downloadBusy = false,
    isReadOnly = false,
    onBack,
    onRefresh,
    onAction,
    onUploadFiles,
    onUploadFolder,
    onExternalDrop,
  }: Props = $props();

  let fileInput = $state<HTMLInputElement>();
  let folderInput = $state<HTMLInputElement>();
  let textPreview = $state<string | null>(null);
  let previewError = $state<string | null>(null);

  const entry = $derived(detail?.entry ?? null);
  const isDirectory = $derived(entry?.kind === FILE_ENTRY_KIND.directory);
  const isRoot = $derived(isDirectory && (!entry?.path || entry.path === "."));
  const isExcluded = $derived(Boolean(entry?.excluded));
  const contentUrl = $derived(entry ? fileContentUrl(entry.rootId, entry.path) : "");
  const mime = $derived(entry?.mimeType ?? "");
  const previewKind = $derived(resolvePreviewKind(entry?.name ?? "", mime, isDirectory));

  const containerKinds = new Set<string>([
    ENTITY_KIND.gallery,
    ENTITY_KIND.audioLibrary,
    ENTITY_KIND.book,
    ENTITY_KIND.movie,
    ENTITY_KIND.videoSeries,
    ENTITY_KIND.videoSeason,
    ENTITY_KIND.comicSeries,
    ENTITY_KIND.comicVolume,
    ENTITY_KIND.collection,
  ]);
  const leafKinds = new Set<string>([
    ENTITY_KIND.video,
    ENTITY_KIND.videoEpisode,
    ENTITY_KIND.image,
    ENTITY_KIND.audioTrack,
    ENTITY_KIND.bookChapter,
    ENTITY_KIND.comicInstallment,
  ]);

  const primaryLinked = $derived.by(() => {
    const linked = detail?.linkedEntities;
    if (isExcluded) return null;
    if (!linked?.length) return null;
    if (linked.length === 1) return linked[0];
    const matchKinds = isDirectory ? containerKinds : leafKinds;
    return linked.find((e) => matchKinds.has(e.kind)) ?? linked[0];
  });
  const heroCard = $derived(
    primaryLinked
      ? entityReferenceToThumbnailCard(
          { id: primaryLinked.entityId, kind: primaryLinked.kind, title: primaryLinked.title, thumbnailUrl: primaryLinked.coverUrl },
        )
      : null,
  );
  const linkedCards = $derived(
    isExcluded ? [] : (detail?.linkedEntities ?? [])
      .filter((linked) => linked.entityId !== primaryLinked?.entityId)
      .map((linked) =>
        entityReferenceToThumbnailCard(
          { id: linked.entityId, kind: linked.kind, title: linked.title, thumbnailUrl: linked.coverUrl },
        ),
      ),
  );

  function resolvePreviewKind(name: string, mimeType: string, directory: boolean): "image" | "video" | "audio" | "text" | "none" {
    if (directory || isExcluded || !detail?.canPreview) return "none";
    if (mimeType.startsWith("image/")) return "image";
    if (mimeType.startsWith("video/")) return "video";
    if (mimeType.startsWith("audio/")) return "audio";
    if (mimeType.startsWith("text/")) return "text";
    if (/\.(json|md|markdown|xml|srt|vtt|log|txt|csv|nfo)$/i.test(name)) return "text";
    return "none";
  }

  function formatDate(value: string | null | undefined): string {
    if (!value) return "—";
    return new Intl.DateTimeFormat(undefined, {
      dateStyle: "medium",
      timeStyle: "short",
    }).format(new Date(value));
  }

  const fileMetaRows = $derived.by(() => {
    if (!entry || !detail) return [];
    const rows: { label: string; value: string }[] = [];
    if (isDirectory) {
      if (detail.directoryTotalSizeBytes != null) rows.push({ label: "Total size", value: formatFileSize(detail.directoryTotalSizeBytes) });
      if (detail.directoryFileCount != null) rows.push({ label: "Files", value: detail.directoryFileCount.toLocaleString() });
    } else {
      rows.push({ label: "Size", value: formatFileSize(entry.sizeBytes) });
    }
    rows.push({ label: "Kind", value: isDirectory ? "Folder" : "File" });
    if (isExcluded) rows.push({ label: "Excluded", value: "Library scans skip this path" });
    rows.push({ label: "Modified", value: formatDate(entry.modifiedAt) });
    rows.push({ label: "Created", value: formatDate(detail.createdAt) });
    if (entry.mimeType) rows.push({ label: "MIME", value: entry.mimeType });
    return rows;
  });

  function pickFiles(input: HTMLInputElement, onPicked: Props["onUploadFiles"]): void {
    onPicked?.(input.files);
    // Without a reset, picking the same files again after a failed upload fires no change event.
    input.value = "";
  }

  function handleDragOver(event: DragEvent): void {
    if (!event.dataTransfer?.types.includes("Files")) return;
    event.preventDefault();
    event.dataTransfer.dropEffect = isReadOnly ? "none" : "copy";
  }

  function handleDrop(event: DragEvent): void {
    if (!event.dataTransfer?.types.includes("Files")) return;
    event.preventDefault();
    if (!isReadOnly) onExternalDrop?.(event.dataTransfer);
  }

  $effect(() => {
    textPreview = null;
    previewError = null;
    if (previewKind !== "text" || !contentUrl) return;

    const controller = new AbortController();
    void (async () => {
      try {
        const response = await fetch(contentUrl, {
          headers: { Range: "bytes=0-262143" },
          signal: controller.signal,
        });
        if (!response.ok) throw new Error(`Preview ${response.status}`);
        const text = await response.text();
        if (controller.signal.aborted) return;
        textPreview = text.length > 262144 ? `${text.slice(0, 262144)}\n...` : text;
      } catch (previewLoadError) {
        if (!controller.signal.aborted) {
          previewError = previewLoadError instanceof Error ? previewLoadError.message : "Preview failed";
        }
      }
    })();

    return () => controller.abort();
  });
</script>

<section class="detail-pane" aria-label="File details" ondragover={handleDragOver} ondrop={handleDrop}>
  <div class="detail-header">
    {#if mobile}
      <Button variant="secondary" size="icon-sm" class="back-to-tree" type="button" onclick={onBack} aria-label="Back to folders"><ArrowLeft /></Button>
    {/if}
    <div class="min-w-0 flex-1">
      {#if ancestors.length && onOpen}
        <nav class="mb-1 flex flex-wrap items-center gap-x-1 text-text-muted" aria-label="Folder path">
          {#each ancestors as folder (folder.treePath)}
            <Button variant="ghost" size="xs" class="h-auto max-w-full whitespace-normal px-1 py-1 text-left [overflow-wrap:anywhere]" onclick={() => onOpen?.(folder.treePath)}>
              {#if !folder.path}<HardDrive />{/if}{folder.name}
            </Button>
            <ChevronRight class="size-3" />
          {/each}
        </nav>
      {/if}
      <div class="flex flex-wrap items-baseline gap-x-3 gap-y-1">
        <h1 class="min-w-0 font-heading text-lg font-semibold [overflow-wrap:anywhere]">{entry?.name ?? (loading ? "Opening…" : "Libraries")}</h1>
        {#if isReadOnly}<Badge>Read-only</Badge>{/if}
        {#if entry && !isDirectory}
          <span class="font-mono text-xs text-text-muted">{formatFileSize(entry.sizeBytes)}</span>
        {:else if detail?.directoryTotalSizeBytes != null}
          <span class="font-mono text-xs text-text-muted">{formatFileSize(detail.directoryTotalSizeBytes)}</span>
        {/if}
      </div>
    </div>
    <Button variant="ghost" size="icon-sm" type="button" onclick={onRefresh} aria-label="Refresh details" disabled={loading}>
      <RefreshCw />
    </Button>
  </div>

  {#if loading}
    <div class="state-panel">Loading…</div>
  {:else if !detail || !entry}
    <div class="detail-body">
      {#if onOpen}
        <FolderContents {entries} {onOpen} libraries />
      {:else}
        <div class="state-panel empty"><Folder class="size-6" />Select a file or folder to view details</div>
      {/if}
    </div>
  {:else}
    <div class="detail-toolbar">
      {#if isDirectory && !isReadOnly}
        <Button variant="primary" size="sm" type="button" onclick={() => fileInput?.click()}><Upload />Upload</Button>
        <Button variant="secondary" size="sm" type="button" onclick={() => folderInput?.click()}><FolderUp />Upload folder</Button>
        <Button variant="secondary" size="sm" type="button" onclick={() => onAction?.("new-folder")}><FolderPlus />New folder</Button>
      {/if}
      <Button variant={isDirectory && !isReadOnly ? "ghost" : "primary"} size="sm" type="button"
        onclick={() => onAction?.("download")} disabled={downloadBusy} aria-label="Download">
        <Download />Download
      </Button>
      {#if isDirectory}
        <Button variant="ghost" size="sm" type="button" onclick={() => onAction?.("rescan")}><ScanLine />Rescan</Button>
      {/if}
      {#if !isRoot && !isReadOnly}
        {#if !isDirectory}
          <Button variant="secondary" size="sm" type="button" onclick={() => onAction?.("rename")}><Pencil />Rename</Button>
          <Button variant="secondary" size="sm" type="button" onclick={() => onAction?.("move")}><FolderInput />Move</Button>
        {/if}
        <DropdownMenu.Root>
          <DropdownMenu.Trigger aria-label="More file actions" class={buttonVariants({variant: "secondary", size: "icon-sm"})}><Ellipsis /></DropdownMenu.Trigger>
          <DropdownMenu.Content align="end">
            {#if isDirectory}
              <DropdownMenu.Item onSelect={() => onAction?.("rename")}><Pencil />Rename</DropdownMenu.Item>
              <DropdownMenu.Item onSelect={() => onAction?.("move")}><FolderInput />Move</DropdownMenu.Item>
            {/if}
            {#if isExcluded}
              <DropdownMenu.Item onSelect={() => onAction?.("remove-exclusion")}><Undo2 />Remove exclusion</DropdownMenu.Item>
            {:else}
              <DropdownMenu.Item onSelect={() => onAction?.("exclude")}><ShieldOff />Exclude from scans</DropdownMenu.Item>
            {/if}
            <DropdownMenu.Separator />
            <DropdownMenu.Item class="text-error-text" onSelect={() => onAction?.("delete")}><Trash2 />Delete</DropdownMenu.Item>
          </DropdownMenu.Content>
        </DropdownMenu.Root>
      {/if}
    </div>

    <input
      bind:this={fileInput}
      class="hidden-input"
      type="file"
      multiple
      onchange={(event) => pickFiles(event.currentTarget, onUploadFiles)}
    />
    <input
      bind:this={folderInput}
      class="hidden-input"
      type="file"
      multiple
      webkitdirectory
      onchange={(event) => pickFiles(event.currentTarget, onUploadFolder)}
    />

    <div class="detail-body">
      {#if isReadOnly}<p class="text-xs text-text-muted">This library is managed by the connected application.</p>{/if}
      {#if isDirectory && onOpen}
        {#key entry.rootId + ":" + entry.path}
          <FolderContents {entries} {onOpen} {onBulk} readOnly={isReadOnly} />
        {/key}
      {/if}
      {#if previewKind !== "none"}
        <div class="preview" data-kind={previewKind}>
          {#if previewError}
            <div class="state-panel error">{previewError}</div>
          {:else if previewKind === "image"}
            <img onerror={() => previewError = "Image preview unavailable."} src={contentUrl} alt={entry.name} />
          {:else if previewKind === "video"}
            <!-- svelte-ignore a11y_media_has_caption -->
            <video onerror={() => previewError = "Video preview unavailable in this browser."} src={contentUrl} controls preload="metadata"></video>
          {:else if previewKind === "audio"}
            <audio onerror={() => previewError = "Audio preview unavailable in this browser."} src={contentUrl} controls></audio>
          {:else if previewKind === "text"}
            <pre>{textPreview ?? "Loading preview…"}</pre>
          {/if}
        </div>
      {/if}

      <section class="properties-card" aria-labelledby="file-properties-heading">
        {#if heroCard}
          <div class="entity-hero" aria-label="Associated entity">
            <EntityThumbnail card={heroCard} linkable selectable={false} titleSize="compact" />
          </div>
        {/if}
        <MetadataCard title="Properties" icon={Info} rows={fileMetaRows} />
      </section>

      {#if linkedCards.length > 0}
        <div class="section-label">Linked entities</div>
        <div class="linked-grid">
          <EntityGrid
            cards={linkedCards}
            scrollMaxHeight={null}
            initialPageSize={100}
            minScale={3}
            maxScale={6}
          />
        </div>
      {/if}
    </div>
  {/if}
</section>

<style>
  .detail-pane {
    container-type: inline-size;
    display: flex;
    flex-direction: column;
    width: 100%;
    max-width: 100%;
    min-width: 0;
    min-height: 0;

    overflow: hidden;
    background: var(--color-bg);
    height: 100%;
  }

  .detail-header {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    min-width: 0;
    border-bottom: 1px solid var(--color-border-subtle);
    background: var(--color-surface-1);
    flex: none;
    padding: 0.875rem 1rem;
  }

  .detail-toolbar {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.5rem;
    flex: none;
    min-width: 0;
    border-bottom: 1px solid var(--color-border-subtle);
    padding: 0.625rem 1rem;
    background: var(--color-surface-1);
  }

  .hidden-input {
    display: none;
  }

  .detail-body {
    flex: 1;
    min-height: 0;
    overflow-y: auto;
    overflow-x: hidden;
    min-width: 0;
    max-width: 100%;
    display: flex;
    flex-direction: column;
    gap: 1rem;
    padding: 1rem;
  }

  .section-label {
    color: var(--color-text-disabled);
    font-family: var(--font-mono);
    font-size: 0.65rem;
    font-weight: 500;
    text-transform: uppercase;
    letter-spacing: 0.06em;
    padding-top: 0.25rem;
  }

  .properties-card {
    display: grid;
    min-width: 0;
    max-width: 100%;
    gap: 0.75rem;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-sm);
    background: var(--color-surface-1);
    padding: 0.75rem;
    box-shadow: var(--shadow-well);
  }

  .entity-hero {
    width: min(100%, 13rem);
  }

  .entity-hero :global(.entity-thumbnail) {
    width: 100%;
  }

  .linked-grid {
    margin: 0 -0.75rem;
    min-width: 0;
    max-width: calc(100% + 1.5rem);
    padding: 0.25rem 0.5rem;
  }

  .preview {
    display: grid;
    min-width: 0;
    max-width: 100%;
    flex: none;
    min-height: 12rem;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-sm);
    background: var(--color-surface-1);
    box-shadow: var(--shadow-well);
    overflow: hidden;
  }

  .preview img,
  .preview video {
    width: 100%;
    height: 100%;
    max-height: 50vh;
    object-fit: contain;
  }

  .preview audio {
    align-self: center;
    width: min(36rem, calc(100% - 2rem));
    margin: 1rem auto;
  }

  .preview pre {
    margin: 0;
    min-width: 0;
    max-width: 100%;
    overflow-x: hidden;
    overflow-y: auto;
    max-height: 40vh;
    padding: 0.6rem;
    color: var(--color-text-secondary);
    font-family: var(--font-mono);
    font-size: 0.72rem;
    line-height: 1.55;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
    word-break: break-word;
  }

  .state-panel {
    display: grid;
    flex: 1;
    place-items: center;
    align-content: center;
    color: var(--color-text-disabled);
    text-align: center;
    font-size: 0.8rem;
  }

  .state-panel.empty {
    gap: 0.5rem;
  }

  .state-panel.error {
    color: var(--color-error-text);
  }

  @container (min-width: 34rem) {
    .properties-card:has(.entity-hero) {
      grid-template-columns: minmax(10rem, 13rem) minmax(0, 1fr);
      align-items: start;
    }
  }

  @media (min-width: 900px) {
    .detail-header :global(.back-to-tree) { display: none; }
  }
</style>
