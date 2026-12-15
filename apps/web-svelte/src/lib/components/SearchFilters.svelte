<script lang="ts">
  import { Clock, FolderOpen, Heart, HardDrive, ListFilter, X } from "@lucide/svelte";
  import { Button, Select, ToggleGroup } from "@prismedia/ui-svelte";
  import { ENTITY_KIND, ENTITY_LIST_SORT, ENTITY_LIST_STATUS } from "$lib/api/generated/codes";
  import { fetchEntities, fetchEntityThumbnails, type EntityThumbnail } from "$lib/api/entities";
  import { fetchAccessibleLibraryRoots } from "$lib/api/settings";
  import type { LibraryRootSummary } from "$lib/api/generated/model";
  import { ENTITY_ENGAGEMENT_MODE, ENTITY_KIND_DEFINITIONS } from "$lib/entities/entity-codes";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { ALL_SEARCH_KINDS, type SearchEntityKind, type SearchFilters } from "$lib/search/models";
  import { activeSearchFilters } from "$lib/search/search-url";
  import { SEARCH_KIND_CONFIG } from "./search-kind-config";
  import EntityPicker, { type EntityPickerItem } from "./forms/EntityPicker.svelte";
  import FormField from "./forms/FormField.svelte";
  import ToggleChip from "./forms/ToggleChip.svelte";
  import StarRatingPicker from "./StarRatingPicker.svelte";

  interface Props {
    id: string;
    open: boolean;
    kinds: SearchEntityKind[];
    filters: SearchFilters;
    minRating: number | null;
    onKinds: (selection: string[]) => void;
    onChange: (filters: SearchFilters) => void;
    onRating: (rating: number | null) => void;
    onReset: () => void;
    onDone: () => void;
  }

  let { id, open, kinds, filters, minRating, onKinds, onChange, onRating, onReset, onDone }: Props = $props();
  const nsfw = useNsfw();
  const hideNsfw = $derived(nsfw.mode === "off");
  const allKinds = $derived(kinds.length === ALL_SEARCH_KINDS.length);
  const reading = $derived(kinds.every(kind => ENTITY_KIND_DEFINITIONS[kind].engagementMode === ENTITY_ENGAGEMENT_MODE.reading));
  const video = $derived(kinds.every(kind => kind === ENTITY_KIND.movie || kind === ENTITY_KIND.video || kind === ENTITY_KIND.videoSeries));
  const progress = $derived([
    { value: "", label: "Any progress" },
    { value: ENTITY_LIST_STATUS.unwatched, label: reading ? "Unread" : video ? "Unwatched" : "Not started" },
    { value: ENTITY_LIST_STATUS.inProgress, label: "In progress" },
    { value: ENTITY_LIST_STATUS.watched, label: reading ? "Read" : video ? "Watched" : "Finished" },
  ]);
  const durations = [
    { value: "", label: "Any duration" },
    ...[30, 60, 90, 120, 150, 180].map(minutes => ({
      value: String(minutes * 60), label: minutes % 60 ? `Up to ${minutes} min` : `Up to ${minutes / 60} hr`,
    })),
  ];
  const duration = $derived(String(filters.durationMaxSeconds ?? ""));
  const durationLabel = $derived(durations.find(option => option.value === duration)?.label ?? `Up to ${duration} sec`);
  const ids = $derived(filters.relationIds?.split(",") ?? []);
  let selected = $state.raw<EntityPickerItem[]>([]);
  let roots = $state.raw<LibraryRootSummary[] | null>(null);
  let rootsFailed = $state(false);
  const libraries = $derived((roots ?? []).filter(root => !hideNsfw || !root.isNsfw));
  const libraryName = $derived(libraries.find(root => root.id === filters.libraryRootId)?.label ?? "Selected library");
  const choices = $derived(ids.map(key => selected.find(item => item.id === key) ??
    { id: key, title: "Selected person or tag", thumbnailUrl: null }));

  function update(patch: SearchFilters) {
    onChange(activeSearchFilters({ ...filters, ...patch }));
  }

  function choice(item: EntityThumbnail): EntityPickerItem {
    return { id: item.id, title: item.title, thumbnailUrl: item.coverThumbUrl ?? item.coverUrl,
      subtitle: item.kind === ENTITY_KIND.person ? "Person" : "Tag" };
  }

  async function findRelations(query: string) {
    const response = await fetchEntities({
      kind: [ENTITY_KIND.person, ENTITY_KIND.tag].join(","), query: query || undefined,
      sort: ENTITY_LIST_SORT.relevance, hideNsfw, limit: 20,
    });
    return response.items.map(choice);
  }

  function changeRelations(items: EntityPickerItem[]) {
    selected = items;
    update({ relationIds: items.map(item => item.id).join(",") });
  }

  // Only identifiers travel in links. Resolve their names under the current visibility rules.
  $effect(() => {
    const keys = ids;
    const hidden = hideNsfw;
    selected = [];
    if (!keys.length) return;
    const controller = new AbortController();
    void fetchEntityThumbnails(keys, { hideNsfw: hidden, signal: controller.signal }).then(items => {
      if (!controller.signal.aborted) selected = items.filter(item => item.kind === ENTITY_KIND.person || item.kind === ENTITY_KIND.tag).map(choice);
    }).catch(() => { /* Keep unavailable choices removable. */ });
    return () => controller.abort();
  });

  $effect(() => {
    if ((!open && !filters.libraryRootId) || roots || rootsFailed) return;
    const controller = new AbortController();
    void fetchAccessibleLibraryRoots({ signal: controller.signal }).then(items => {
      if (!controller.signal.aborted) roots = items;
    }).catch(() => { if (!controller.signal.aborted) rootsFailed = true; });
    return () => controller.abort();
  });

  const chips = $derived.by(() => {
    const items: { label: string; remove: () => void }[] = [];
    if (!allKinds) for (const kind of kinds) {
      items.push({ label: SEARCH_KIND_CONFIG[kind].label, remove: () => onKinds(kinds.filter(value => value !== kind)) });
    }
    if (filters.status) items.push({ label: progress.find(option => option.value === filters.status)!.label, remove: () => update({ status: undefined }) });
    if (filters.hasFile != null) items.push({ label: filters.hasFile ? "On disk" : "No file", remove: () => update({ hasFile: undefined }) });
    if (duration) items.push({ label: durationLabel, remove: () => update({ durationMaxSeconds: undefined }) });
    if (filters.favorite) items.push({ label: "Favorites", remove: () => update({ favorite: undefined }) });
    if (filters.organized != null) items.push({ label: filters.organized ? "Organized" : "Unorganized", remove: () => update({ organized: undefined }) });
    if (minRating) items.push({ label: minRating === 5 ? "5 stars" : `${minRating}+ stars`, remove: () => onRating(null) });
    if (filters.libraryRootId) items.push({ label: libraryName, remove: () => update({ libraryRootId: undefined }) });
    for (const item of choices) items.push({ label: item.title, remove: () => changeRelations(choices.filter(value => value.id !== item.id)) });
    return items;
  });
</script>

{#if open}
  <section {id} aria-label="Search filters" class="flex min-w-0 flex-col gap-3 rounded-md border border-border bg-card p-3 sm:gap-4 sm:p-4">
    <div class="flex items-center justify-between gap-3">
      <h2 class="font-heading text-sm font-medium">Media types</h2>
      <div class="flex items-center gap-2">
        <Button size="sm" variant="ghost" disabled={!chips.length} onclick={onReset}>Reset filters</Button>
        <Button size="sm" onclick={onDone}>Done</Button>
      </div>
    </div>
    <ToggleGroup.Root type="multiple" variant="outline" spacing={2} class="w-full flex-wrap justify-start"
      aria-label="Search entity kinds" bind:value={() => allKinds ? [] : kinds, onKinds}>
      {#each ALL_SEARCH_KINDS as kind (kind)}
        {@const config = SEARCH_KIND_CONFIG[kind]}
        <ToggleGroup.Item value={kind}><config.icon aria-hidden="true" />{config.label}</ToggleGroup.Item>
      {/each}
    </ToggleGroup.Root>
    <div class="grid grid-cols-2 gap-3 border-t border-border pt-4 lg:grid-cols-4">
      {#if filters.status || kinds.some(kind => ENTITY_KIND_DEFINITIONS[kind].engagementMode !== ENTITY_ENGAGEMENT_MODE.none)}
        <FormField label="Progress" icon={ListFilter}>
          <Select ariaLabel="Progress" value={filters.status ?? ""} options={progress} onchange={status => update({ status })} />
        </FormField>
      {/if}
      {#if duration || kinds.some(kind => ENTITY_KIND_DEFINITIONS[kind].engagementMode === ENTITY_ENGAGEMENT_MODE.playback)}
        <FormField label="Duration" icon={Clock}>
          <Select ariaLabel="Duration" value={duration} placeholder={durationLabel} options={durations}
            onchange={value => update({ durationMaxSeconds: Number(value) || undefined })} />
        </FormField>
      {/if}
      {#if libraries.length || filters.libraryRootId}
        <FormField label="Library" icon={FolderOpen} class="col-span-2 lg:col-span-1">
          <Select ariaLabel="Library" value={filters.libraryRootId ?? ""} placeholder={libraryName}
            options={[{ value: "", label: "All libraries" }, ...libraries.map(root => ({ value: root.id, label: root.label }))]}
            onchange={libraryRootId => update({ libraryRootId })} />
        </FormField>
      {:else if rootsFailed}
        <Button variant="ghost" onclick={() => { rootsFailed = false; }}>Retry libraries</Button>
      {/if}
      <div class="col-span-2 min-w-0 lg:col-span-1">
        {#key hideNsfw}
          <EntityPicker label="People and tags" placeholder="Match all selected…" addNewLabel="person or tag"
            values={choices} onChange={changeRelations} onSearch={findRelations} />
        {/key}
      </div>
    </div>
    <div class="flex flex-wrap items-center gap-2">
      <ToggleChip icon={Heart} onLabel="Favorites" value={!!filters.favorite} onChange={value => update({ favorite: value || undefined })} />
      <ToggleChip icon={HardDrive} onLabel={filters.hasFile === false ? "No file" : "On disk"}
        value={filters.hasFile != null} onChange={value => update({ hasFile: value || undefined })} />
      <ToggleChip onLabel={filters.organized ? "Organized" : "Unorganized"}
        value={filters.organized != null} onChange={value => update({ organized: value ? false : undefined })} />
      <div class="flex flex-wrap items-center gap-2 lg:ml-3">
        <span class="text-sm">Minimum rating</span>
        <StarRatingPicker value={minRating} onChange={onRating} ariaLabelPrefix="Minimum" />
      </div>
    </div>
  </section>
{:else if chips.length}
  <div class="flex flex-wrap items-center gap-2">
    {#each chips as chip}
      <Button variant="outline" size="sm" class="max-w-full" onclick={chip.remove}>
        <span class="truncate">{chip.label}</span><X aria-hidden="true" />
      </Button>
    {/each}
    {#if chips.length > 1}<Button variant="ghost" size="sm" onclick={onReset}>Reset filters</Button>{/if}
  </div>
{/if}
