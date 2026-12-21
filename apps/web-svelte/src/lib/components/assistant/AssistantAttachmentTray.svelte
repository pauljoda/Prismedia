<script lang="ts">
  import { File, RotateCcw, X } from "@lucide/svelte";
  import { Button, Checkbox } from "@prismedia/ui-svelte";
  import { formatBytes } from "$lib/utils/format";
  import type { AssistantUploads } from "$lib/assistant/assistant-uploads.svelte";
  import type { AssistantChatModelOption } from "$lib/api/generated/model";
  import { modelKey } from "$lib/components/settings/assistant/assistant-models";

  let { uploads, model, admin }: { uploads: AssistantUploads; model: AssistantChatModelOption | null; admin: boolean } = $props();
  const connection = $derived(model ? modelKey(model) : "");
</script>

{#if uploads.items.length || uploads.problem}
  <div class="flex max-h-52 flex-col gap-1.5 overflow-auto px-1 py-0.5">
    {#each uploads.items as item (item)}
      <div class="flex items-center gap-2 rounded-sm border border-border-subtle bg-surface-3 p-1.5">
        {#if item.preview}
          <img src={item.preview} alt="" class="size-10 shrink-0 rounded-xs object-cover" />
        {:else}
          <File class="mx-2 size-5 shrink-0 text-text-muted" aria-hidden="true" />
        {/if}
        <div class="min-w-0 flex-1">
          <div class="truncate text-sm" title={item.file.name}>{item.file.name}</div>
          <div class="text-xs text-text-muted" role="status">
            {#if item.error}{item.error}
            {:else if !item.ready}Uploading · {Math.floor(100 * item.received / item.file.size)}%
            {:else}{formatBytes(item.file.size)} · {item.sharingWith && item.sharingWith === connection && model && item.canShare(model) ? "Sharing with " + model.providerName : "Name and size only"}{/if}
          </div>
          {#if item.canShare(model)}
            <label class="mt-1 flex items-center gap-1.5 text-xs text-text-secondary">
              <Checkbox checked={!!connection && item.sharingWith === connection} onchange={value => item.sharingWith = value ? connection : ""} />
              {item.preview ? "Share resized image" : "Share first 4,000 characters"}
            </label>
          {:else if item.preview && model?.allowsAttachments}
            <p class="text-xs text-text-secondary">Choose a model that accepts images to share this screenshot.</p>
          {/if}
        </div>
        {#if item.error}<Button variant="ghost" size="icon-xs" aria-label="Retry upload" onclick={() => item.transfer()}><RotateCcw class="size-4" /></Button>{/if}
        <Button variant="ghost" size="icon-xs" aria-label={`Remove ${item.file.name}`} onclick={() => uploads.remove(item)}><X class="size-4" /></Button>
      </div>
    {/each}
    {#if uploads.items.length}
      <p class="text-xs text-text-muted">Temporary files expire in 24 hours.
        {#if !model}
          Choose a chat model to send attachments.
        {:else if !model.allowsAttachments && uploads.items.some(file => file.preview || file.text)}
          {#if admin}<a href="/settings/assistant" class="underline">Enable chat attachments</a> on this connection to share content.
          {:else}This connection only accepts file details.{/if}
        {/if}
      </p>
    {/if}
    {#if uploads.problem}<p role="alert" class="text-xs text-text-secondary">{uploads.problem}</p>{/if}
  </div>
{/if}
