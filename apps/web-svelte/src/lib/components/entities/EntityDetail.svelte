<script module lang="ts">
  export type {
    EntityDetailActionButton,
    EntityDetailActionVariant,
    EntityDetailPosterSize,
    EntityDetailProps,
    EntityDetailSection,
    EntityDetailTab,
    EntityMetadataPatch,
    EntityMetadataUpdateRequest,
  } from "./entity-detail-types";
</script>

<script lang="ts">
  import { ENTITY_KIND, THUMBNAIL_HOVER_KIND } from "$lib/api/generated/codes";
  import { tick } from "svelte";
  import { goto } from "$app/navigation";
  import { resolve } from "$app/paths";
  import {
    Badge as ClassificationIcon,
    ArrowUpRight,
    BarChart3,
    Building2,
    Calendar,
    Camera,
    Database,
    Fingerprint,
    Star,
    Heart,
    Flame,
    HardDrive,
    CheckCircle,
    Link,
    ListOrdered,
    MonitorCog,
    SlidersHorizontal,
    Sparkles,
    Pencil,
    Play,
    Users,
  } from "@lucide/svelte";
  import { Badge, Button, Tabs, buttonVariants, Dialog, PaperCut } from "@prismedia/ui-svelte";
  import EntityDetailEditLayout from "./EntityDetailEditLayout.svelte";
  import EntityDetailArtworkEditor from "./EntityDetailArtworkEditor.svelte";
  import type { EntityDetailCard, EntityDetailCardFull } from "$lib/entities/entity-detail";
  import { renderEntityDescriptionMarkdown } from "$lib/entities/entity-detail-markdown";
  import {
    DEFAULT_STANDALONE_METADATA_SECTION_IDS,
  } from "$lib/entities/entity-detail";
  import {
    entityReferenceToThumbnailCard,
    toAspectRatioValue,
    type EntityThumbnailCard,
  } from "$lib/entities/entity-thumbnail";
  import EntityThumbnail from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import MetadataCard from "$lib/components/MetadataCard.svelte";
  import EntityExternalLibrary from "$lib/components/integrations/EntityExternalLibrary.svelte";
  import MetadataCardGrid from "$lib/components/MetadataCardGrid.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import EntityDateEditRequest from "./EntityDateEditRequest.svelte";
  import EntityTagChips from "./EntityTagChips.svelte";
  import EntityDetailHeroControls from "./EntityDetailHeroControls.svelte";
  import MarkdownEditor from "$lib/components/forms/MarkdownEditor.svelte";
  import EntityPicker from "$lib/components/forms/EntityPicker.svelte";
  import FormField from "$lib/components/forms/FormField.svelte";
  import ToggleChip from "$lib/components/forms/ToggleChip.svelte";
  import TextField from "$lib/components/forms/TextField.svelte";
  import EntityContentFinder from "$lib/components/acquisitions/EntityContentFinder.svelte";
  import { requestKindForEntityKind } from "$lib/requests/request-helpers";
  import { acquisitionStatusDisplay } from "$lib/requests/acquisition-status-display";
  import { isWanted, isNsfw as hasNsfwCapability } from "$lib/api/capabilities";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { CREDIT_ROLE, ENTITY_FILE_ROLE, type EntityFileRoleCode } from "$lib/entities/entity-codes";
  import type { EntityDetailEditDraft } from "$lib/entities/entity-detail-edit";
  import { searchTags } from "$lib/entities/entity-picker-search";
  import type {
    EntityDetailProps,
    EntityDetailSection,
    EntityDetailTab,
  } from "./entity-detail-types";
  import { entityPaper } from "$lib/entities/entity-paper";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";
  import { EntityDetailArtworkController } from "./entity-detail-artwork-controller.svelte";
  import EntityDetailDirtyTabDialog from "./EntityDetailDirtyTabDialog.svelte";
  import UnsavedChangesGuard from "$lib/components/forms/UnsavedChangesGuard.svelte";
  import EntityDetailEditControls from "./EntityDetailEditControls.svelte";
  import EntityDetailMetadataSection from "./EntityDetailMetadataSection.svelte";
  import { EntityDetailEditController } from "./entity-detail-edit-controller.svelte";
  import { useEntityArtworkTransition } from "$lib/motion/entity-artwork-transition";
  import { managedHoldingInputHref, managedHoldingSourceHref } from "$lib/integrations/managed-holding-route";
  import { useSession } from "$lib/stores/session.svelte";

  const artworkTransition = useEntityArtworkTransition();
  const session = useSession();

  const PORTRAIT_KINDS: ReadonlySet<string> = new Set<string>([ENTITY_KIND.person, ENTITY_KIND.bookAuthor, ENTITY_KIND.musicArtist]);

  type Props = EntityDetailProps;

  let {
    card,
    wantedStatus,
    onRatingChange,
    onFavoriteToggle,
    onOrganizedToggle,
    peopleLabel = "Cast & Crew",
    defaultCreditRole = CREDIT_ROLE.person,
    posterSize = "medium",
    ratingBusy = false,
    showHero = true,
    compactHero = false,
    showFlagActions = true,
    tabs = [],
    acquisition,
    initialTabId,
    allowExternalAcquisitionTab = false,
    standaloneMetadataSectionIds = DEFAULT_STANDALONE_METADATA_SECTION_IDS,
    onMetadataSave,
    onImageAssetUpload,
    onImageAssetClear,
    sections = [],
    heroMeta,
    heroBadges,
    heroPrimary,
    actionButtons = [],
    managementMenuLabel,
    beforeBody,
    afterBody,
    extraSections,
    sectionContent,
  }: Props = $props();

  let activeTabId = $state("");

  const isFavorite = $derived(card.flags.find((f) => f.code === "favorite")?.active ?? false);
  const isNsfw = $derived(
    card.flags.find((f) => f.code === "nsfw")?.active ??
      hasNsfwCapability(card.entity.capabilities),
  );
  const isOrganized = $derived(card.flags.find((f) => f.code === "organized")?.active ?? false);
  const nsfw = useNsfw();
  const paper = $derived(entityPaper(card.entity.kind));
  const KindIcon = $derived(entityKindIcon(card.entity.kind));
  /** People are shown as round portraits; everything else keeps the shape of its cover. */
  const portrait = $derived(PORTRAIT_KINDS.has(card.entity.kind));
  const externalLibraryProvenance = $derived(card.externalLibraryProvenance ?? null);
  const externalLibraryLink = $derived.by(() => {
    if (!session.isAdmin || !externalLibraryProvenance) return null;
    const holding = externalLibraryProvenance.holding;
    const identities = Object.entries(holding?.item.expectedExternalIds ?? {});
    const hasIdentityPin = identities.length > 0
      && identities.every(([provider, value]) => provider.trim().length > 0 && value.trim().length > 0);
    return {
      href: holding && hasIdentityPin
        ? managedHoldingInputHref(externalLibraryProvenance.connectionId, holding.item)
        : managedHoldingSourceHref(externalLibraryProvenance.connectionId, holding?.item.entityKind ?? card.entity.kind),
      label: holding && hasIdentityPin ? "Open connected title" : "Browse source",
      ariaLabel: holding && hasIdentityPin
        ? `Open ${externalLibraryProvenance.connectionName} connected title`
        : `Browse ${externalLibraryProvenance.connectionName} connected source`,
    };
  });

  $effect(() => {
    if (nsfw.mode === "off" && isNsfw) {
      void goto(resolve("/"), { replaceState: true });
    }
  });

  type HeroMode = "image" | "paper";
  const managementTab: EntityDetailTab = {
    id: "ai-management", label: "AI Management", icon: Sparkles, sections: [], readOnly: true,
  };
  const standaloneDetailsTabId = "entity-details";
  const externalLibraryTabId = "external-library";

  const renderedDescription = $derived(renderEntityDescriptionMarkdown(card.description));
  const hasStandaloneBodyContent = $derived(Boolean(renderedDescription) || card.tags.length > 0);
  const coreSections = $derived.by((): EntityDetailSection[] => [
    { id: "description", label: "Description" },
    { id: "tags", label: "Tags" },
    { id: "links", label: "Links", icon: Link },
    { id: "studio", label: "Studio", icon: Building2 },
    { id: "credits", label: "Credits", icon: Users },
    { id: "photo", label: "Photo", icon: Camera },
    { id: "stats", label: "Stats", icon: BarChart3 },
    { id: "dates", label: "Dates", icon: Calendar },
    { id: "technical", label: "Technical", icon: MonitorCog },
    { id: "progress", label: "Progress", icon: Play },
    { id: "positions", label: "Positions", icon: ListOrdered },
    { id: "classification", label: "Classification", icon: ClassificationIcon },
    { id: "rating", label: "Rating", icon: Star },
    { id: "flags", label: "Flags", icon: CheckCircle },
    { id: "source", label: "Source", icon: Database },
    { id: "sources", label: "Sources", icon: Database },
    { id: "fingerprints", label: "Fingerprints", icon: Fingerprint },
  ]);
  // Route-provided sections take precedence so a route can override a core section's
  // label or flags (e.g. credits labeled "Members" on artists) by re-declaring its id.
  const availableSections = $derived([...sections, ...coreSections]);
  const cardFull = $derived(card as EntityDetailCard & Partial<EntityDetailCardFull>);
  let pictureTarget = $state<string | null>(null);
  const canAdjustChildren = $derived(session.isAdmin && (
    card.entity.kind === ENTITY_KIND.videoSeries || card.entity.kind === ENTITY_KIND.videoSeason ||
    card.entity.kind === ENTITY_KIND.gallery
  ));
  const visibleActionButtons = $derived.by(() => {
    const actions = actionButtons.filter((action) => !action.hidden);
    if (canAdjustChildren) actions.unshift({
      id: "picture-settings", label: "Picture settings", icon: SlidersHorizontal,
      onClick: () => { pictureTarget = card.entity.id; },
    });
    return actions;
  });
  const routeTabs = $derived.by(() => {
    const result = tabs.filter(tab => tabHasContent(tab)
      && (!externalLibraryProvenance || allowExternalAcquisitionTab || tab.id !== "acquisition"));
    const index = result.findIndex(tab => tab.id === "acquisition");
    if (index >= 0 && acquisition && !acquisition.monitorUnavailableReason && !isNsfw
      && session.isAdmin && session.ai?.enabled && session.ai.upgradeReady
      && requestKindForEntityKind(card.entity.kind)) {
      result.splice(index, 0, managementTab);
    }
    return result;
  });
  const visibleTabs = $derived.by((): EntityDetailTab[] => {
    if (!externalLibraryProvenance) return routeTabs;

    const externalLibraryTab: EntityDetailTab = {
      id: externalLibraryTabId,
      label: "External library",
      icon: HardDrive,
      sections: [],
    };
    const contentTabs = routeTabs.length > 0
      ? routeTabs
      : [{
          id: standaloneDetailsTabId,
          label: "Details",
          sections: [...new Set(["description", "tags", ...standaloneMetadataSectionIds])],
        }];

    return [contentTabs[0], externalLibraryTab, ...contentTabs.slice(1)];
  });
  const hasTabs = $derived(visibleTabs.length > 0);
  const activeTab = $derived(visibleTabs.find((tab) => tab.id === (activeTabId || initialTabId)) ?? visibleTabs[0] ?? null);
  const activeTabSections = $derived(activeTab ? sectionsForTab(activeTab) : []);
  const isExternalLibraryTab = $derived(activeTab?.id === externalLibraryTabId);
  const isStandaloneDetailsTab = $derived(activeTab?.id === standaloneDetailsTabId);
  const standaloneMetadataSections = $derived.by(() =>
    standaloneMetadataSectionIds
      .map(findSection)
      .filter((section): section is EntityDetailSection => Boolean(section))
      .filter(sectionHasContent),
  );
  const artwork = new EntityDetailArtworkController({
    card: () => card,
    metadataSave: () => onMetadataSave,
    upload: () => onImageAssetUpload,
    clear: () => onImageAssetClear,
  });
  const edit = new EntityDetailEditController({
    card: () => card,
    flags: () => ({ isFavorite, isNsfw, isOrganized }),
    hasTabs: () => hasTabs,
    activeTab: () => activeTab,
    activeTabSections: () => activeTabSections.filter(sectionEditable),
    standaloneSections: () => standaloneEditSections,
    ratingMax: () => card.rating?.max ?? 5,
    save: () => onMetadataSave,
    activateTab: (tabId) => (activeTabId = tabId),
    onStart: artwork.clearError,
  });
  const editDraft = edit.draft;
  const isEditingActiveTab = $derived(edit.isEditingActiveTab);
  const pendingTabId = $derived(edit.pendingTabId);
  const savingEdit = $derived(edit.saving);
  const displayHero = $derived(artwork.displayHeader);
  const displayPoster = $derived(artwork.displayPoster);
  const heroMode = $derived<HeroMode>(displayHero && showHero && !isEditingActiveTab ? "image" : "paper");
  const effectivePosterSize = $derived(isEditingActiveTab && posterSize === "none" ? "medium" : posterSize);
  const posterCard = $derived.by(() => posterCardForDisplay());
  const posterFrameAspectRatio = $derived(posterCard ? toAspectRatioValue(posterCard.aspectRatio) : undefined);
  const posterVisible = $derived(effectivePosterSize !== "none" && (posterCard !== null || isEditingActiveTab));
  const posterHasAsset = $derived(Boolean(displayPoster));
  const headerHasAsset = $derived(Boolean(displayHero));
  const canManageImages = $derived(artwork.canManage);
  const editableArtwork = $derived([
    { role: ENTITY_FILE_ROLE.poster, label: "Poster", hasAsset: posterHasAsset, preview: displayPoster?.src },
    { role: ENTITY_FILE_ROLE.backdrop, label: "Header", hasAsset: headerHasAsset, preview: displayHero?.src },
  ].filter(asset => artwork.supports(asset.role)));
  const canEdit = $derived(Boolean(onMetadataSave));
  const canEditActiveTab = $derived(canEdit && !isExternalLibraryTab && !activeTab?.readOnly);
  const editActionLabel = $derived(activeTab ? `Edit ${activeTab.label}` : "Edit details");
  const cancelEditActionLabel = $derived(activeTab ? `Cancel ${activeTab.label}` : "Cancel editing");
  const standaloneSections = $derived.by(() => {
    const ids = ["description", "tags", ...standaloneMetadataSectionIds];
    return [...new Set(ids)]
      .map(findSection)
      .filter((section): section is EntityDetailSection => Boolean(section))
      .filter((section) => !section.hidden);
  });
  const standaloneEditSections = $derived(standaloneSections.filter(sectionEditable));
  const editValidationErrors = $derived(edit.validationErrors);
  const saveDisabled = $derived(edit.saveDisabled);
  const editErrors = $derived.by(() =>
    [...editValidationErrors, edit.error, artwork.error].filter((error): error is string => Boolean(error)),
  );

  function updateEditDraft<Key extends keyof EntityDetailEditDraft>(
    key: Key,
    value: EntityDetailEditDraft[Key],
  ): void {
    editDraft[key] = value;
  }

  function findSection(sectionId: string): EntityDetailSection | null {
    return availableSections.find((section) => section.id === sectionId) ?? null;
  }

  function sectionEditable(section: EntityDetailSection): boolean {
    if (section.hidden) return false;
    if (section.editable != null) return section.editable;
    return [
      "description",
      "tags",
      "studio",
      "credits",
      "links",
      "dates",
      "stats",
      "positions",
      "classification",
      "rating",
      "flags",
    ].includes(section.id);
  }

  function sectionHasContent(section: EntityDetailSection): boolean {
    if (section.hidden) return false;
    if (isEditingActiveTab && sectionEditable(section)) return true;

    return sectionHasDisplayContent(section);
  }

  function sectionHasDisplayContent(section: EntityDetailSection): boolean {
    if (section.hidden) return false;

    switch (section.id) {
      case "description":
        return Boolean(renderedDescription);
      case "tags":
        return card.tags.length > 0;
      case "links":
        return card.links.length > 0;
      case "studio":
        return Boolean(cardFull.studio);
      case "credits":
        return (cardFull.credits?.length ?? 0) > 0;
      case "stats":
        return (cardFull.stats?.length ?? 0) > 0;
      case "dates":
        return (cardFull.dates?.length ?? 0) > 0;
      case "photo":
        return (cardFull.photo?.length ?? 0) > 0;
      case "technical":
        return (cardFull.technical?.length ?? 0) > 0;
      case "progress":
        return Boolean(cardFull.progress);
      case "positions":
        return (cardFull.positions?.length ?? 0) > 0;
      case "classification":
        return Boolean(cardFull.classification);
      case "rating":
        return Boolean(card.rating);
      case "flags":
        return card.flags.length > 0;
      case "source":
      case "sources":
        return (cardFull.sources?.length ?? 0) > 0 || (cardFull.fingerprints?.length ?? 0) > 0 || Boolean(cardFull.acquisitionAttribution);
      case "fingerprints":
        return (cardFull.fingerprints?.length ?? 0) > 0;
      default:
        return Boolean(sectionContent);
    }
  }

  function tabHasContent(tab: EntityDetailTab): boolean {
    // A tab stays reachable when any of its sections can be edited, even with no display
    // content yet — otherwise empty metadata (external IDs, dates, …) could never be added.
    return tab.sections
      .map(findSection)
      .filter((section): section is EntityDetailSection => Boolean(section))
      .some((section) => sectionHasDisplayContent(section) || (canEdit && sectionEditable(section) && !section.hidden));
  }

  function sectionsForTab(tab: EntityDetailTab): EntityDetailSection[] {
    return tab.sections
      .map(findSection)
      .filter((section): section is EntityDetailSection => Boolean(section))
      .filter(sectionHasContent);
  }

  let detailElement: HTMLElement;
  function startEdit(tab?: EntityDetailTab) {
    edit.start(tab);
    void tick().then(() => {
      if (isEditingActiveTab) detailElement?.scrollIntoView?.({ block: "start" });
    });
  }
  const cancelEdit = edit.cancel;
  const requestTab = edit.requestTab;
  const stayOnDirtyTab = edit.stayOnDirtyTab;
  const discardDirtyTab = edit.discardDirtyTab;
  const saveEdit = edit.save;

  function posterCardForDisplay(): EntityThumbnailCard | null {
    const poster = displayPoster;
    if (poster) {
      return {
        ...(card.posterCard ?? entityReferenceToThumbnailCard(card.entity)),
        cover: { src: poster.src, alt: poster.alt, role: ENTITY_FILE_ROLE.poster },
        hover: { kind: THUMBNAIL_HOVER_KIND.none },
      };
    }

    if (!isEditingActiveTab) {
      return card.posterCard;
    }
    return {
      ...entityReferenceToThumbnailCard(card.entity, { cover: null }),
      hover: { kind: THUMBNAIL_HOVER_KIND.none },
    };
  }

  function roleSupported(role: EntityFileRoleCode): boolean {
    return artwork.supports(role);
  }

  async function handleAssetDrop(role: EntityFileRoleCode, event: DragEvent) {
    event.preventDefault();
    const file = event.dataTransfer?.files?.[0];
    if (file) await uploadAsset(role, file);
  }

  function preventAssetDrag(event: DragEvent) {
    event.preventDefault();
    if (event.dataTransfer) event.dataTransfer.dropEffect = "copy";
  }

  async function uploadAsset(role: EntityFileRoleCode, file: File) {
    await artwork.uploadAsset(role, file);
  }

</script>

{#snippet descriptionContent()}
  {#if renderedDescription}
    <div class="description-content markdown-body">
      {@html renderedDescription}
    </div>
  {/if}
{/snippet}

{#snippet tagsContent()}
  <EntityTagChips tags={card.tags} />
{/snippet}

{#snippet descriptionSection()}
  <div class="detail-body">
    {@render descriptionContent()}
  </div>
{/snippet}

{#snippet tagsSection()}
  <div class="detail-body">
    {@render tagsContent()}
  </div>
{/snippet}

{#snippet descriptionEditSection()}
  <section class="detail-section edit-section">
    <TextField
      value={editDraft.title}
      onChange={(v) => (editDraft.title = v)}
      label="Title"
      placeholder="Entity title"
    />
    <div class="edit-inline-grid">
      <TextField
        value={editDraft.ratingText}
        onChange={(v) => (editDraft.ratingText = v)}
        label="Rating"
        helper="0 to {card.rating?.max ?? 5}; empty clears"
        type="number"
        min="0"
        max={card.rating?.max ?? 5}
      />
      <FormField label="Flags">
        <div class="edit-flag-chips">
          <ToggleChip value={editDraft.isFavorite} onChange={(v) => (editDraft.isFavorite = v)} onLabel="Favorite" icon={Heart} />
          <ToggleChip value={editDraft.isNsfw} onChange={(v) => (editDraft.isNsfw = v)} onLabel="NSFW" variant="warning" icon={Flame} />
          <ToggleChip value={editDraft.isOrganized} onChange={(v) => (editDraft.isOrganized = v)} onLabel="Organized" icon={CheckCircle} />
        </div>
      </FormField>
    </div>
    <MarkdownEditor
      value={editDraft.description}
      onChange={(v) => (editDraft.description = v)}
      label="Description"
      placeholder="Write a description…"
    />
  </section>
{/snippet}

{#snippet tagsEditSection()}
  <section class="detail-section edit-section">
    <EntityPicker
      values={editDraft.tagPicks}
      onChange={(v) => {
        editDraft.tagPicks = v;
      }}
      onSearch={searchTags}
      label="Tags"
      placeholder="Search tags…"
      canAddNew={true}
      addNewLabel="tag"
      mode="multi"
    />
  </section>
{/snippet}

{#snippet renderDetailSection(section: EntityDetailSection)}
  {@const editingSection = isEditingActiveTab && sectionEditable(section)}
  {#if editingSection && section.id === "description"}
    {@render descriptionEditSection()}
  {:else if editingSection && section.id === "tags"}
    {@render tagsEditSection()}
  {:else if section.id === "description"}
    {@render descriptionSection()}
  {:else if section.id === "tags"}
    {@render tagsSection()}
  {:else}
    <EntityDetailMetadataSection
      {card}
      {defaultCreditRole}
      draft={editDraft}
      editing={editingSection}
      onDraftChange={updateEditDraft}
      {peopleLabel}
      {section}
      {sectionContent}
    />
  {/if}
{/snippet}

{#snippet defaultDetailContent()}
  {#if isEditingActiveTab || hasStandaloneBodyContent || afterBody || standaloneMetadataSections.length > 0 || extraSections}
    <div class="detail-content-card detail-content-card--standalone">
      {#if isEditingActiveTab}
        <div class="detail-tab-sections">
          <EntityDetailEditLayout sections={standaloneSections.filter(sectionHasContent)} item={renderDetailSection} />
        </div>
      {:else if hasStandaloneBodyContent}
        <div class="detail-body">
          {@render descriptionContent()}
          {@render tagsContent()}
        </div>
      {/if}

      <!-- Kind-specific content between body and metadata (studio, credits, etc.).
           Padded at this base level so every page's afterBody is inset consistently and never
           hugs the card edges — pages should not re-add their own horizontal padding. -->
      {#if afterBody}
        <div class="detail-after-body">
          {@render afterBody()}
        </div>
      {/if}

      <!-- Lower metadata sections -->
      {#if (!isEditingActiveTab && standaloneMetadataSections.length > 0) || extraSections}
        <div class="metadata-sections">
          {#if extraSections}
            {@render extraSections()}
          {/if}

          {#if !isEditingActiveTab}
            <MetadataCardGrid>
              {#each standaloneMetadataSections as section (section.id)}
                {@render renderDetailSection(section)}
              {/each}
            </MetadataCardGrid>
          {/if}
        </div>
      {/if}
    </div>
  {/if}
{/snippet}

{#snippet externalLibraryContent()}
  {#if externalLibraryProvenance}
    <EntityExternalLibrary origin={externalLibraryProvenance} sourceLink={externalLibraryLink}
      hasSourceMedia={card.entity.hasSourceMedia === true} />
  {/if}
{/snippet}

<EntityDateEditRequest
  {canEdit}
  {hasTabs}
  {visibleTabs}
  {standaloneEditSections}
  onEditTab={(tab) => {
    activeTabId = tab.id;
    startEdit(tab);
  }}
  onEditStandalone={() => startEdit()}
/>

<article
  bind:this={detailElement}
  class="entity-detail"
  class:has-primary={Boolean(heroPrimary) && !isEditingActiveTab}
  class:editing={isEditingActiveTab}
  class:compact-hero={compactHero && !isEditingActiveTab}
  class:leads={showHero && !isEditingActiveTab}
  data-poster-size={effectivePosterSize}
  data-hero-mode={heroMode}
  style={paper.style}
>
  <!-- Hero -->
  <div
    class="hero"
    role="group"
    aria-label="Header artwork"
    data-hero-mode={heroMode}
    data-asset-dropzone={isEditingActiveTab && roleSupported(ENTITY_FILE_ROLE.backdrop) ? ENTITY_FILE_ROLE.backdrop : undefined}
    ondrop={(event) => void handleAssetDrop(ENTITY_FILE_ROLE.backdrop, event)}
    ondragover={preventAssetDrag}
  >

    {#snippet heroContent()}
      <div class="hero-content" class:has-poster={posterVisible}>
        {#if posterVisible}
          <div
            class="poster-frame"
            class:portrait
            role="group"
            aria-label="Poster artwork"
            style:aspect-ratio={posterFrameAspectRatio}
            data-asset-dropzone={isEditingActiveTab && roleSupported(ENTITY_FILE_ROLE.poster) ? ENTITY_FILE_ROLE.poster : undefined}
            ondrop={(event) => void handleAssetDrop(ENTITY_FILE_ROLE.poster, event)}
            ondragover={preventAssetDrag}
          >
            {#if posterCard}
              <EntityThumbnail card={posterCard} linkable={false} mediaOnly={true} showBadges={false} interactive={false} hoverPreviewsEnabled={false} imageLoading="eager" onArtworkLoad={(image) => artworkTransition?.receive(card.entity.id, image)} />
            {/if}
          </div>
        {/if}

        <div class="hero-text">
          {#if isEditingActiveTab}
            <span class="text-caption font-medium text-text-secondary">{editActionLabel}</span>
          {/if}
          <div class="hero-heading">
            <h1 class="hero-title">{card.entity.title}</h1>
            {#if !isEditingActiveTab && isWanted(card.entity.capabilities)}
              {@const status = acquisitionStatusDisplay(wantedStatus === undefined ? card.posterCard?.wantedStatus : wantedStatus)}
              {@const StatusIcon = status.icon}
              <div class="mt-1.5">
                <Badge variant="outline" aria-label={`Acquisition status: ${status.label}`}>
                  <StatusIcon data-icon="inline-start" aria-hidden="true" />
                  {status.label}
                </Badge>
              </div>
            {/if}
          </div>

          {#if !isEditingActiveTab}
            <div class="meta-row">
              <KindIcon class="kind-icon" aria-hidden="true" />
              {@render heroMeta?.()}
            </div>

            {#if heroPrimary}
              <div class="hero-primary">{@render heroPrimary()}</div>
            {/if}
            <EntityDetailHeroControls
              actionButtons={visibleActionButtons}
              {managementMenuLabel}
              canEdit={canEditActiveTab}
              {cancelEditActionLabel}
              {card}
              {editActionLabel}
              editing={isEditingActiveTab}
              {heroBadges}
              {isFavorite}
              {isNsfw}
              {isOrganized}
              onCancelEdit={cancelEdit}
              {onFavoriteToggle}
              {onOrganizedToggle}
              {onRatingChange}
              onStartEdit={() => startEdit(activeTab ?? undefined)}
              {ratingBusy}
              {savingEdit}
              {showFlagActions}
            />
          {/if}
        </div>
      </div>
    {/snippet}


    {#if heroMode === "image"}
      <!-- The page's largest picture, so it is fetched first. -->
      <img
        class="backdrop"
        src={displayHero!.src}
        alt=""
        decoding="async"
        fetchpriority="high"
        referrerpolicy="no-referrer"
      />
    {/if}
    <div class="title-sheet">
      {#if heroMode === "image"}
        <!-- The same address as the picture above, so nothing more is fetched. -->
        <div class="reflection" aria-hidden="true">
          <img src={displayHero!.src} alt="" decoding="async" referrerpolicy="no-referrer" />
        </div>
      {:else}
        <PaperCut at="var(--cut-at)" />
      {/if}
      {@render heroContent()}
    </div>
  </div>

  {#if isEditingActiveTab && canManageImages && editableArtwork.length}
    <EntityDetailArtworkEditor assets={editableArtwork} busyRole={artwork.busyRole} onUpload={artwork.uploadAsset} onClear={artwork.clearAsset} />
  {/if}

  {#if beforeBody && !isEditingActiveTab}
    {@render beforeBody()}
  {/if}

  {#if hasTabs}
    <div class="detail-tabs">
      <Tabs.Root class="gap-0" activationMode="manual" bind:value={() => activeTab?.id ?? "", requestTab}>
      <Tabs.List class="max-w-full justify-start overflow-x-auto" aria-label="Detail sections">
        {#each visibleTabs as tab (tab.id)}
          {@const TabIcon = tab.icon}
          <Tabs.Trigger
            value={tab.id}
            id={`entity-detail-tab-${tab.id}`}
          >
            {#if TabIcon}
              <TabIcon class="detail-tab-icon h-3.5 w-3.5" />
            {/if}
            <span>{tab.label}</span>
            {#if tab.count != null && tab.count > 0}
              <strong>{tab.count}</strong>
            {/if}
          </Tabs.Trigger>
        {/each}
      </Tabs.List>

      {#if activeTab}
        <Tabs.Content
          value={activeTab.id}
          class={isStandaloneDetailsTab
            ? "detail-tab-panel"
            : "detail-tab-panel detail-content-card detail-content-card--tabbed"}
          id={`entity-detail-panel-${activeTab.id}`}
          aria-labelledby={`entity-detail-tab-${activeTab.id}`}
        >
          {#key activeTab.id}
            {#if isStandaloneDetailsTab}
              {@render defaultDetailContent()}
            {:else if activeTab.id === managementTab.id && acquisition}
              <div class="detail-tab-sections">
                {#key card.entity.id}
                  <EntityContentFinder id={card.entity.id} kind={card.entity.kind}
                    monitored={acquisition.monitorActive} openAcquisition={() => requestTab("acquisition")} />
                {/key}
              </div>
            {:else if isExternalLibraryTab}
              <div class="detail-tab-sections">
                {@render externalLibraryContent()}
              </div>
            {:else}
              <div class="detail-tab-sections">
              {#if activeTabSections.length === 0 && !isEditingActiveTab}
                {@const EmptyTabIcon = activeTab.icon ?? Pencil}
                <StatePlaceholder
                  icon={EmptyTabIcon}
                  title={`No ${activeTab.label.toLowerCase()} yet`}
                >
                  {#if canEditActiveTab}
                    <Button
                      type="button"
                      variant="secondary"
                      size="sm"
                      onclick={() => startEdit(activeTab ?? undefined)}
                    >
                      <Pencil class="h-3.5 w-3.5" />
                      Edit {activeTab.label}
                    </Button>
                  {/if}
                </StatePlaceholder>
              {:else if isEditingActiveTab}
                <EntityDetailEditLayout sections={activeTabSections} item={renderDetailSection} />
              {:else}
                <MetadataCardGrid>
                  {#each activeTabSections as section (section.id)}
                    {@render renderDetailSection(section)}
                  {/each}
                </MetadataCardGrid>
              {/if}
              </div>
            {/if}
          {/key}
        </Tabs.Content>
      {/if}
      </Tabs.Root>
    </div>
  {:else}
    {@render defaultDetailContent()}
  {/if}
  {#if isEditingActiveTab}
    <EntityDetailEditControls
      changedFields={edit.changedFields}
      cancelLabel={activeTab && !isStandaloneDetailsTab ? cancelEditActionLabel : "Cancel editing"}
      errors={editErrors}
      onCancel={cancelEdit}
      onSave={() => void saveEdit()}
      {saveDisabled}
      saveLabel={activeTab && !isStandaloneDetailsTab ? `Save ${activeTab.label}` : "Save changes"}
      saving={savingEdit}
    />
  {/if}
</article>

<UnsavedChangesGuard dirty={edit.dirty} />
{#if canAdjustChildren && pictureTarget === card.entity.id}
  {#await import("../PictureEditor.svelte") then editor}
    <editor.default entityId={card.entity.id} title={card.entity.title} kind={card.entity.kind}
      onClose={() => pictureTarget = null} />
  {:catch}
    <Dialog open onClose={() => pictureTarget = null} ariaLabel="Picture settings">
      <p class="p-4">Couldn’t open picture settings. Please reload this page.</p>
      <Button onclick={() => pictureTarget = null}>Close</Button>
    </Dialog>
  {/await}
{/if}

<EntityDetailDirtyTabDialog open={Boolean(pendingTabId)} onStay={stayOnDirtyTab} onDiscard={discardDirtyTab} />

<style>
  .entity-detail { display: grid; gap: 1.5rem; min-width: 0; }
  .entity-detail > * { min-width: 0; }

  /* ── Header ──────────────────────────────────────────────
     The title sheet carries the artwork, name and actions. A wide picture is shown above it and mirrored
     behind it. Without one, the kind's own papers fan out at the sheet's far side. */

  .hero {
    position: relative;
    isolation: isolate;
    container-type: inline-size;
    overflow: hidden;
    border-radius: var(--radius-lg);
    background: var(--paper-grain) 0 0 / 256px var(--entity-deep);
    box-shadow: var(--shadow-panel);
  }

  /* A header that leads its page runs up under the see-through top bar and out to the page's edges. */
  .leads .hero {
    --bar: calc(var(--prismedia-canvas-header-height, 0px) + var(--spacing-gutter));
    margin: calc(-1 * var(--bar)) calc(-1 * var(--spacing-gutter)) 0;
    border-radius: 0;
  }

  .title-sheet { --cut-at: calc(100% - 4.5rem); position: relative; isolation: isolate; padding: 1.25rem var(--spacing-gutter) 1.5rem; }
  .title-sheet > :global(.paper-cut) { z-index: -1; }
  .leads .hero[data-hero-mode="paper"] .title-sheet { padding-top: calc(var(--bar) + 0.75rem); }

  .backdrop, .title-sheet { --backdrop-height: clamp(12rem, 48cqi, 24rem); --backdrop-fade: 2.75rem; }
  .backdrop { position: relative; z-index: 1; display: block; width: 100%; height: var(--backdrop-height); mask: linear-gradient(to top, transparent, rgb(0 0 0 / 0.04) 15%, rgb(0 0 0 / 0.18) 35%, rgb(0 0 0 / 0.5) 58%, rgb(0 0 0 / 0.86) 82%, black) bottom / 100% var(--backdrop-fade) no-repeat, linear-gradient(black, black) top / 100% calc(100% - var(--backdrop-fade)) no-repeat; object-fit: cover; object-position: 50% 30%; animation: fade-in var(--duration-normal) linear; }
  /* Shades only the strip under the see-through top bar, so its text stays readable over any picture. */
  .leads .hero[data-hero-mode="image"]::before { content: ""; position: absolute; z-index: 2; inset: 0 0 auto; height: 7rem; background: linear-gradient(rgb(0 0 0 / 0.55), transparent); }

  .hero[data-hero-mode="image"] .title-sheet { isolation: auto; }

  /* The picture fades into its own mirror image, dark enough to read on. */
  .reflection { position: absolute; z-index: 0; inset: calc(-1 * var(--backdrop-fade)) 0 0; overflow: hidden; }
  .reflection img {
    position: absolute;
    inset: 0 0 auto;
    width: 100%;
    height: max(100%, var(--backdrop-height));
    object-fit: cover;
    object-position: 50% 30%;
    transform: scale(1.05, -1.1);
    filter: blur(15px) saturate(0.82) brightness(0.42);
    animation: fade-in var(--duration-normal) linear;
  }
  .reflection::after { content: ""; position: absolute; inset: 0; background: linear-gradient(rgb(0 0 0 / 0.1), rgb(0 0 0 / 0.6)); }
  .hero[data-hero-mode="image"] .hero-content { position: relative; z-index: 2; }

  /* Phones: the cover sits beside the name, and everything to press takes the full width below. */
  .hero-content { display: grid; gap: 0.35rem 1rem; align-content: start; }
  .hero-content.has-poster { grid-template-columns: var(--poster-width) minmax(0, 1fr); }
  .hero-text { display: contents; }
  .hero-text > :global(*) { grid-column: 1 / -1; min-width: 0; }
  .has-poster .hero-text > :is(.hero-heading, .meta-row) { grid-column: 2; }
  .has-poster .hero-heading { align-self: end; }

  .poster-frame {
    position: relative;
    grid-row: 1 / span 2;
    width: 100%;
    border-radius: var(--radius-md);
    box-shadow: var(--shadow-elevated);
  }
  /* The cover lies across the edge of the picture, which ties the two sheets together and saves a phone its height. */
  .hero[data-hero-mode="image"] .poster-frame:not(.portrait) { margin-top: -3.5rem; }
  .poster-frame.portrait { aspect-ratio: 1 !important; border-radius: 50%; }
  .poster-frame :global(.entity-thumbnail) { width: 100%; height: 100%; border-radius: inherit; }
  .poster-frame :global(.media) { height: 100%; aspect-ratio: auto !important; border-radius: inherit; box-shadow: none; }
  .poster-frame.portrait :global(:is(.entity-thumbnail, .media)) { border-radius: 50%; }

  [data-poster-size="small"] .hero-content { --poster-width: 5.5rem; }
  [data-poster-size="medium"] .hero-content { --poster-width: 6.5rem; }
  [data-poster-size="large"] .hero-content { --poster-width: 7.5rem; }

  .hero-heading { min-width: 0; }
  .hero-title { margin: 0; font-size: clamp(1.7rem, 4.2cqi, 3.5rem); text-wrap: balance; overflow-wrap: anywhere; }

  .meta-row { display: flex; flex-wrap: wrap; align-items: center; gap: 0 0.875rem; min-width: 0; color: var(--color-text-accent); font-size: 1rem; font-weight: 500; line-height: 1.5rem; overflow-wrap: anywhere; }
  .has-poster .meta-row { align-self: start; }
  .meta-row :global(.kind-icon) { flex: none; width: 1.15rem; height: 1.15rem; color: var(--entity-accent); }
  .meta-row :global(.meta-item) { min-width: 0; max-width: 100%; }
  .meta-row :global(.meta-item .meta-item-label) { margin-right: 0.3rem; color: var(--color-text-muted); }
  .meta-row :global(a.meta-item) { color: var(--color-text-primary); text-decoration: underline; text-decoration-color: transparent; text-underline-offset: 0.25em; transition: text-decoration-color var(--duration-fast) var(--ease-default); }
  .meta-row :global(a.meta-item:hover) { text-decoration-color: currentColor; }
  .meta-row :global(.meta-sep) { display: none; }

  .hero-primary { margin-top: 0.85rem; }
  .hero-primary:empty, .hero-text :global(.position-badges:empty) { display: none; }

  [data-asset-dropzone="poster"],
  [data-asset-dropzone="backdrop"] { outline: 1px dashed var(--color-border-strong); outline-offset: -0.35rem; }

  @container (min-width: 44rem) {
    .backdrop, .title-sheet { --backdrop-height: clamp(18rem, 31cqi, 28rem); --backdrop-fade: 4rem; }
    /* The cut stays past the poster and the widest action row. */
    .title-sheet { --cut-at: min(100% - 4.5rem, max(100% - 19rem, 48rem)); padding: 2rem var(--spacing-gutter); }
    .leads .hero[data-hero-mode="paper"] .title-sheet { padding-top: calc(var(--bar) + 1.5rem); }

    .hero-content { display: flex; align-items: flex-end; gap: clamp(1.5rem, 2.6cqi, 2.25rem); }
    .hero-text { display: grid; flex: 1; gap: 0.7rem; min-width: 0; }
    .hero-content.has-poster .hero-text > :global(*) { grid-column: 1; }
    .hero-content:not(.has-poster) .hero-text { max-width: calc(100% - 13rem); }
    .poster-frame { flex: none; width: var(--poster-width); }
    .hero[data-hero-mode="image"] .poster-frame:not(.portrait) { margin-top: -6rem; }
    .poster-frame.portrait { width: 11rem; }
    .hero-primary { margin-top: 0.35rem; }

    [data-poster-size="small"] .hero-content { --poster-width: 9rem; }
    [data-poster-size="medium"] .hero-content { --poster-width: 11rem; }
    [data-poster-size="large"] .hero-content { --poster-width: clamp(11rem, 17cqi, 14rem); }
    .compact-hero .hero-content { align-items: center; }
  }

  /* While editing, the header steps back but keeps its drop targets. */
  .entity-detail.editing { scroll-margin-top: calc(var(--prismedia-canvas-header-height, 3.5rem) + 1rem); }
  .editing .backdrop { display: none; }
  .editing .hero .title-sheet { min-height: 0; padding: 1rem 1.25rem; background: none; box-shadow: none; }
  .editing .hero-content { display: flex; align-items: center; gap: 1rem; width: 100%; }
  .editing .poster-frame { flex: none; width: 3.25rem; }
  .editing .hero-text { display: grid; gap: 0.1rem; }
  .editing .hero-text > :global(*) { grid-column: 1 !important; }
  .editing .hero-title { font-size: 1.25rem; }

  /* ── Body ──────────────────────────────────────────────── */

  .detail-tabs { min-width: 0; }
  .detail-tabs :global(.detail-tab-panel) { min-width: 0; margin-top: 1rem; }

  .entity-detail :global(.detail-content-card) {
    min-width: 0;
    border-radius: var(--radius-lg);
    background: var(--paper-grain) 0 0 / 256px var(--color-surface-1);
    box-shadow: var(--shadow-panel);
  }

  /* A list or grid is already a sheet of its own; a second one around it would only cost it width. */
  .entity-detail :global(.detail-content-card:has(.track-list, .toolbar-shell)) { background: none; box-shadow: none; }
  .entity-detail :global(.detail-content-card:has(.track-list, .toolbar-shell) .detail-tab-sections) { padding: 0; }

  .detail-tab-sections, .detail-body, .detail-after-body, .metadata-sections { min-width: 0; padding: 1rem; }
  .detail-body { display: grid; }
  .detail-body + .detail-after-body { padding-top: 0; }
  .metadata-sections { display: grid; gap: 0.75rem; }
  .detail-tab-sections .detail-body { padding: 0; }
  .detail-section { min-width: 0; }

  @media (min-width: 640px) {
    .detail-tab-sections, .detail-body, .detail-after-body, .metadata-sections { padding: 1.5rem; }
  }

  /* ── Description (markdown) ─────────────────────────────── */

  .description-content {
    max-width: 68ch;
    color: var(--color-text-secondary);
    font-size: 1rem;
    line-height: 1.65;
    padding: 0.5rem 0 1rem;
  }

  .description-content :global(p) {
    margin: 0 0 0.65rem;
  }

  .description-content :global(p:last-child) {
    margin-bottom: 0;
  }

  .description-content :global(a) {
    color: var(--entity-accent);
    text-decoration: underline;
    text-decoration-color: color-mix(in srgb, var(--entity-accent) 40%, transparent);
    text-underline-offset: 2px;
  }

  .description-content :global(a:hover) {
    text-decoration-color: var(--entity-accent);
  }

  .description-content :global(strong) {
    color: var(--color-text-primary);
    font-weight: 600;
  }

  .description-content :global(em) {
    font-style: italic;
  }

  .description-content :global(code) {
    padding: 0.1em 0.35em;
    font-variant-numeric: tabular-nums;
    font-size: 0.82em;
    color: var(--color-text-primary);
    background: var(--color-surface-3);
    border: 1px solid var(--color-border-subtle);
    border-radius: 3px;
  }

  .description-content :global(pre) {
    margin: 0.65rem 0;
    padding: 0.75rem 1rem;
    background: var(--color-surface-3);
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-xs);
    overflow-x: auto;
  }

  .description-content :global(pre code) {
    padding: 0;
    border: none;
    background: none;
  }

  .description-content :global(ul),
  .description-content :global(ol) {
    margin: 0.5rem 0;
    padding-left: 1.4rem;
  }

  .description-content :global(li) {
    margin-bottom: 0.25rem;
  }

  .description-content :global(blockquote) {
    margin: 0.65rem 0;
    padding: 0.5rem 1rem;
    border-left: 3px solid color-mix(in srgb, var(--entity-accent) 40%, transparent);
    color: var(--color-text-muted);
    font-style: italic;
  }

  .description-content :global(h1),
  .description-content :global(h2),
  .description-content :global(h3),
  .description-content :global(h4) {
    margin: 1rem 0 0.5rem;
    font-family: var(--font-heading);
    color: var(--color-text-primary);
  }

  .description-content :global(h1) { font-size: 1.125rem; }
  .description-content :global(h2) { font-size: 1rem; }
  .description-content :global(h3) { font-size: 0.875rem; }

  .description-content :global(hr) {
    border: none;
    border-top: 1px solid var(--color-border-subtle);
    margin: 1rem 0;
  }

  .edit-section {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    min-width: 0;
    gap: calc(var(--spacing) * 4);
  }

  .edit-inline-grid {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    min-width: 0;
    gap: calc(var(--spacing) * 4);
  }

  @media (min-width: 720px) {
    .edit-inline-grid {
      grid-template-columns: minmax(8rem, 0.55fr) minmax(12rem, 1fr);
      align-items: start;
    }
  }

  .edit-flag-chips {
    display: flex;
    flex-wrap: wrap;
    gap: var(--spacing-control-gap);
    min-height: var(--spacing-control);
    align-items: center;
  }


</style>
