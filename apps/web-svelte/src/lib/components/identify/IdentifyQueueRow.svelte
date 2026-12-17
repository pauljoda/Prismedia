<script lang="ts">
  import { ChevronRight, CornerDownRight, Loader2 } from "@lucide/svelte";
  import { Button, Checkbox, cn } from "@prismedia/ui-svelte";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";
  import { proposalImageUrl } from "./identify-review-helpers";
  import { IDENTIFY_QUEUE_STATE, MEDIA_IMAGE_KIND } from "$lib/api/generated/codes";
  import type { PluginProvider } from "$lib/api/identify-types";
  import PluginIcon from "$lib/components/plugins/PluginIcon.svelte";
  import type { IdentifyQueueItem } from "$lib/components/identify/identify-store.svelte";
  import { labelForEntityKind } from "$lib/entities/entity-codes";
  import { bandGradient, mediaFamilyForKind } from "$lib/entities/media-families";

  interface Props {
    item: IdentifyQueueItem;
    provider: PluginProvider | null;
    selected: boolean;
    onToggle: () => void;
    onReview: () => void;
  }

  let { item, provider, selected, onToggle, onReview }: Props = $props();

  const STATE_LABEL: Record<string, string> = {
    [IDENTIFY_QUEUE_STATE.proposal]: "Review",
    [IDENTIFY_QUEUE_STATE.search]: "Choose",
    [IDENTIFY_QUEUE_STATE.queued]: "Queued",
    [IDENTIFY_QUEUE_STATE.searching]: "Searching",
    [IDENTIFY_QUEUE_STATE.applying]: "Applying",
    [IDENTIFY_QUEUE_STATE.done]: "Done",
    [IDENTIFY_QUEUE_STATE.deleted]: "Deleted",
    [IDENTIFY_QUEUE_STATE.error]: "Error",
  };

  const family = $derived(mediaFamilyForKind(item.entityKind));
  const working = $derived(
    item.state === IDENTIFY_QUEUE_STATE.queued ||
      item.state === IDENTIFY_QUEUE_STATE.searching ||
      item.state === IDENTIFY_QUEUE_STATE.applying,
  );
  const confidence = $derived(
    typeof item.proposal?.confidence === "number" ? Math.round(item.proposal.confidence * 100) : null,
  );
  const proposedTitle = $derived.by(() => {
    const proposed = item.proposal?.patch?.title?.trim();
    if (!proposed) return null;
    return proposed.localeCompare(item.title.trim(), undefined, { sensitivity: "accent" }) === 0 ? null : proposed;
  });
  const KindIcon = $derived(entityKindIcon(item.entityKind));
  const cover = $derived(item.entity.coverThumbUrl ?? item.entity.coverUrl ??
    (item.proposal ? proposalImageUrl(item.proposal, [MEDIA_IMAGE_KIND.poster, MEDIA_IMAGE_KIND.cover, MEDIA_IMAGE_KIND.thumbnail]) : null));
  const status = $derived(item.cascadeRunning ? "Updating children"
    : item.state === IDENTIFY_QUEUE_STATE.search
      ? item.candidates.length ? `${item.candidates.length} match${item.candidates.length === 1 ? "" : "es"}` : "Needs a match"
      : STATE_LABEL[item.state] ?? item.state);
  const actionLabel = $derived(
    item.state === IDENTIFY_QUEUE_STATE.search && item.candidates.length > 0 ? "Choose"
    : item.state === IDENTIFY_QUEUE_STATE.proposal
      ? "Review"
      : item.state === IDENTIFY_QUEUE_STATE.done
        ? "View"
        : item.state === IDENTIFY_QUEUE_STATE.error
          ? "Retry"
          : "Identify",
  );
</script>

<li
  class={cn(
    "grid min-w-0 grid-cols-[auto_auto_minmax(0,1fr)_auto] items-center gap-2 px-2.5 py-3 @min-[29rem]:gap-3 @min-[29rem]:px-4",
    "@min-[48rem]:grid-cols-[auto_auto_minmax(0,2fr)_minmax(0,9rem)_minmax(0,10rem)_7rem_auto]",
    selected && "bg-[var(--color-surface-3)]/60",
  )}
>
  <Checkbox size="sm" checked={selected} aria-label="Select {item.title}" onchange={onToggle} />

  <span class="relative block h-12 w-9 shrink-0 overflow-hidden rounded-[var(--radius-xs)] bg-[var(--color-surface-3)]">
    {#if cover}
      <img src={cover} alt="" loading="lazy" decoding="async" referrerpolicy="no-referrer" class="size-full object-cover" />
    {:else}
      <span class="grid size-full place-items-center text-text-muted"><KindIcon class="size-4" aria-hidden="true" /></span>
    {/if}
    <span class="absolute inset-x-0 bottom-0 h-[3px]" style:background={bandGradient(family.accent)} aria-hidden="true"></span>
  </span>

  <div class="min-w-0">
    <p class="flex flex-wrap items-center gap-x-2 font-mono text-[0.62rem] uppercase tracking-[0.12em]">
      <span
        class={cn(
          item.state === IDENTIFY_QUEUE_STATE.proposal && "text-text-primary",
          item.state === IDENTIFY_QUEUE_STATE.search && "text-warning-text",
          item.state === IDENTIFY_QUEUE_STATE.error && "text-error-text",
          working && "text-text-muted",
          item.state === IDENTIFY_QUEUE_STATE.done && "text-text-disabled",
        )}
      >
        {#if working}<Loader2 class="mr-1 inline size-3 animate-spin motion-reduce:animate-none" aria-hidden="true" />{/if}
        {status}
      </span>
      <span class="normal-case tracking-normal text-text-disabled @min-[48rem]:hidden">{labelForEntityKind(item.entityKind)}</span>
    </p>
    <p class={cn("break-words text-sm", proposedTitle ? "text-text-secondary" : "font-medium text-text-primary")}>{item.title}</p>
    {#if proposedTitle}
      <p class="flex min-w-0 items-center gap-1 text-text-primary" title={proposedTitle}>
        <CornerDownRight class="size-3 shrink-0 text-text-muted" aria-hidden="true" />
        <span class="break-words font-heading text-sm font-semibold">{proposedTitle}</span>
      </p>
    {/if}
    {#if provider || confidence !== null}
      <p class="mt-1 break-words text-caption text-text-muted @min-[48rem]:hidden">
        {[provider?.name, confidence !== null ? `${confidence}% match` : null].filter(Boolean).join(" · ")}
      </p>
    {/if}
    {#if item.state === IDENTIFY_QUEUE_STATE.error && item.errorMessage}
      <p class="break-words text-caption text-error-text">{item.errorMessage}</p>
    {/if}
  </div>

  <span class="hidden min-w-0 items-center gap-2 @min-[48rem]:flex">
    <KindIcon class="size-4 shrink-0 text-text-muted" aria-hidden="true" />
    <span class="break-words text-caption text-text-secondary">{labelForEntityKind(item.entityKind)}</span>
  </span>

  <span class="hidden min-w-0 items-center gap-2 @min-[48rem]:flex">
    {#if provider}
      <PluginIcon name={provider.name} iconUrl={provider.iconUrl} class="size-6" />
      <span class="break-words text-caption text-text-secondary">{provider.name}</span>
    {:else}
      <span class="font-mono text-caption text-text-disabled">—</span>
    {/if}
  </span>

  <span class="hidden items-center gap-2 @min-[48rem]:flex" title={confidence === null ? undefined : `${confidence}% match`}>
    {#if confidence !== null}
      <span class="h-1 flex-1 overflow-hidden rounded-[2px] bg-[var(--color-surface-3)]">
        <span class="block h-full bg-[var(--color-text-secondary)]" style:width="{confidence}%"></span>
      </span>
      <span class="w-9 text-right font-mono text-[0.68rem] tabular-nums text-text-secondary">{confidence}%</span>
    {:else}
      <span class="font-mono text-caption text-text-disabled">—</span>
    {/if}
  </span>

  <Button
    variant={item.state === IDENTIFY_QUEUE_STATE.proposal ? "secondary" : "ghost"}
    size="sm"
    title={actionLabel}
    onclick={onReview}
  >
    <span class="sr-only @min-[24rem]:not-sr-only">{actionLabel}</span>
    <ChevronRight aria-hidden="true" />
  </Button>
</li>
