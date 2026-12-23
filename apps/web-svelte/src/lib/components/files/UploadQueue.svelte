<script lang="ts">
  import { Button, Disclosure, Meter } from "@prismedia/ui-svelte";
  import { Check, CircleAlert, CloudUpload, Loader2, RotateCcw, X } from "@lucide/svelte";
  import type { FolderUpload } from "$lib/files/upload-queue.svelte";
  import { formatFileSize } from "$lib/files/file-tree-state";

  let { uploads, retry, dismiss }: {
    uploads: FolderUpload[];
    retry: (upload: FolderUpload, skip?: boolean) => void;
    dismiss: (upload: FolderUpload) => void;
  } = $props();

  const labels = {
    checking: "Checking destination", uploading: "Uploading", stopped: "Cancelled",
    queued: "Queued", failed: "Needs attention", complete: "Uploaded",
  };
</script>

<section class="col-span-full max-h-[35dvh] min-w-0 overflow-auto border-b border-border-default bg-surface-1" aria-label="Upload queue">
  {#each uploads as upload, i (upload)}
    {@const running = upload.state === "checking" || upload.state === "uploading"}
    {@const pending = running || upload.state === "queued"}
    {@const failed = upload.state === "failed"}
    {@const Icon = running ? Loader2 : failed ? CircleAlert : upload.state === "complete" ? Check : CloudUpload}
    <div class="flex min-w-0 flex-wrap items-center gap-x-4 gap-y-2 border-b border-border-subtle px-4 py-3 last:border-0">
      <div class="min-w-0 flex-[1_1_16rem] space-y-1.5 text-sm" role="status">
        <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
          <span class="flex items-center gap-2 font-medium"><Icon class={running ? "size-4 animate-spin" : failed ? "size-4 text-warning-text" : "size-4"} />{labels[upload.state]}</span>
          <span class="min-w-0 [overflow-wrap:anywhere]">{upload.name}</span>
          <span class="tabular-nums text-xs text-text-muted">{formatFileSize(upload.bytes)} · {upload.confirmed}/{upload.count} confirmed{upload.skipped ? ` · ${upload.skipped} skipped` : ""}</span>
        </div>
        <p class="text-xs text-text-secondary [overflow-wrap:anywhere]">To {upload.target.treePath}</p>
        {#if running && upload.confirmed}
          <Meter value={100 * upload.confirmed / upload.count} label="Confirmed files" />
        {/if}
        {#if upload.message}
          <p class="text-xs text-warning-text [overflow-wrap:anywhere]" role={failed && i === uploads.length - 1 ? "alert" : undefined}>{upload.message}</p>
        {/if}
        {#if upload.conflicts.length > 1}
          <Disclosure title="Existing paths" count={upload.conflicts.length}>
            {#each upload.conflicts as path}<p class="text-xs [overflow-wrap:anywhere]">{path}</p>{/each}
          </Disclosure>
        {/if}
      </div>
      <div class="flex flex-wrap items-center gap-2">
        {#if pending}
          <Button variant="secondary" size="sm" onclick={() => upload.cancel()}>Cancel upload</Button>
        {:else}
          {#if upload.state !== "complete"}
            {#if upload.conflicts.length && upload.remaining.length > upload.conflicts.length}
              <Button variant="primary" size="sm" onclick={() => retry(upload, true)}>Skip existing and continue</Button>
            {/if}
            <Button variant="secondary" size="sm" onclick={() => retry(upload)}><RotateCcw />{upload.conflicts.length ? "Recheck" : "Retry"}</Button>
          {/if}
          <Button variant="ghost" size="icon-sm" aria-label={`Dismiss upload of ${upload.name}`} onclick={() => dismiss(upload)}><X /></Button>
        {/if}
      </div>
    </div>
  {/each}
</section>
