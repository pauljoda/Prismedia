<script lang="ts">
  import { page } from "$app/state";
  import { User } from "@lucide/svelte";
  import { fetchEntity, type EntityCardFull } from "$lib/api/entities";
  import { getPersonProfileCapability, getTagPolicyCapability } from "$lib/api/capabilities";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { entityCardToDetailCard, REFERENCE_STANDALONE_METADATA_SECTION_IDS } from "$lib/entities/entity-detail";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { relationshipSearchAction } from "$lib/search/relationship-search-action";
  import MetadataCard from "$lib/components/MetadataCard.svelte";
  import { useIdentifyDetailAction } from "$lib/components/identify/use-identify-detail-action.svelte";
  import { useEntityDetailPage } from "./entity-detail-page-controller.svelte";
  import EntityDetail, { type EntityDetailActionButton } from "./EntityDetail.svelte";
  import EntityDetailHeroDates from "./EntityDetailHeroDates.svelte";
  import EntityDetailPageState from "./EntityDetailPageState.svelte";
  import ReferenceLibrary from "./ReferenceLibrary.svelte";

  const destinations = {
    [ENTITY_KIND.person]: { noun: "Person", label: "People", href: "/people", section: "Credits", prefs: "appearances" },
    [ENTITY_KIND.studio]: { noun: "Studio", label: "Studios", href: "/studios", section: "In your library", prefs: "content" },
    [ENTITY_KIND.tag]: { noun: "Tag", label: "Tags", href: "/tags", section: "Tagged items", prefs: "content" },
  };
  const { kind }: { kind: keyof typeof destinations } = $props();
  const destination = $derived(destinations[kind]);
  const KindIcon = $derived(entityKindIcon(kind));
  const nsfw = useNsfw();
  const detail = useEntityDetailPage<EntityCardFull>({
    loadKey: () => page.params.id ?? "",
    load: ({ signal, nsfwMode }) => fetchEntity(page.params.id ?? "", { signal, hideNsfw: nsfwMode === "off" }),
    breadcrumbs: (entity) => [
      { label: destination.label, href: destination.href },
      { label: entity.title },
    ],
  });
  const entity = $derived(detail.entity);
  const card = $derived(entity ? entityCardToDetailCard(entity) : null);
  const profile = $derived(entity && getPersonProfileCapability(entity.capabilities));
  const tagPolicy = $derived(entity && getTagPolicyCapability(entity.capabilities));
  const identify = useIdentifyDetailAction(() => kind === ENTITY_KIND.tag ? null : entity);
  const actions = $derived.by((): EntityDetailActionButton[] => {
    if (!entity) return [];
    const buttons = kind === ENTITY_KIND.studio ? [] : [relationshipSearchAction(entity.id)];
    if (identify.action) buttons.push(identify.action);
    return buttons;
  });

  interface DetailRow { label: string; value: string }
  const bioRows = $derived.by((): DetailRow[] => {
    if (!profile) return [];
    const rows: DetailRow[] = [];
    if (profile.gender) rows.push({ label: "Gender", value: profile.gender });
    if (profile.country) rows.push({ label: "Country", value: profile.country });
    if (profile.ethnicity) rows.push({ label: "Ethnicity", value: profile.ethnicity });
    if (profile.eyeColor) rows.push({ label: "Eyes", value: profile.eyeColor });
    if (profile.hairColor) rows.push({ label: "Hair", value: profile.hairColor });
    if (profile.height != null) rows.push({ label: "Height", value: `${profile.height} cm` });
    if (profile.weight != null) rows.push({ label: "Weight", value: `${profile.weight} kg` });
    if (profile.measurements) rows.push({ label: "Measurements", value: profile.measurements });
    if (profile.tattoos) rows.push({ label: "Tattoos", value: profile.tattoos });
    if (profile.piercings) rows.push({ label: "Piercings", value: profile.piercings });
    if (profile.disambiguation) rows.push({ label: "Disambiguation", value: profile.disambiguation });
    return rows;
  });

</script>

<svelte:head>
  <title>{entity?.title ?? destination.noun} · Prismedia</title>
</svelte:head>

<EntityDetailPageState
  loadState={detail.loadState}
  errorMessage={detail.errorMessage}
  fallbackError={`Failed to load ${destination.noun.toLowerCase()}.`}
  onRetry={detail.retry}
>
  {#if entity && card}
    {#snippet profileDetails()}
      <MetadataCard title="Details" icon={User} rows={bioRows} />
    {/snippet}
    <EntityDetail
      {card}
      standaloneMetadataSectionIds={REFERENCE_STANDALONE_METADATA_SECTION_IDS}
      sections={[{ id: "tags", label: "Tags", editable: false }]}
      onRatingChange={detail.changeRating}
      onFavoriteToggle={detail.toggleFavorite}
      onOrganizedToggle={detail.toggleOrganized}
      onMetadataSave={detail.saveMetadata}
      ratingBusy={detail.ratingBusy}
      compactHero
      posterSize="small"
      actionButtons={actions}
      extraSections={bioRows.length ? profileDetails : undefined}
      groupHeroControls
    >
      {#snippet heroMeta()}
        <span class="meta-item inline-flex items-center gap-1.5">
          <span class="[&>svg]:size-icon" style:color={entityAccentForKind(kind).primary}><KindIcon /></span>
          {destination.noun}
        </span>
        {#each [profile?.gender, profile?.country, tagPolicy?.ignoreAutoTag && "Auto-tag ignored"].filter(Boolean) as value}
          <span class="meta-sep"></span>
          <span class="meta-item">{value}</span>
        {/each}
        <EntityDetailHeroDates dates={card.dates ?? []} leadingSeparator />
      {/snippet}
      {#snippet beforeBody()}
        {#key entity.id + nsfw.mode}
          <ReferenceLibrary
            id={entity.id}
            title={destination.section}
            prefsKey={`${kind}-${entity.id}-${destination.prefs}`}
            hideNsfw={nsfw.mode !== "show"}
          />
        {/key}
      {/snippet}
    </EntityDetail>
  {/if}
</EntityDetailPageState>
