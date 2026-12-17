<script lang="ts">
  import { Badge, buttonVariants, cn, DropdownMenu, ToggleButton } from "@prismedia/ui-svelte";
  import StarRatingPicker from "../StarRatingPicker.svelte";
  import { CheckCircle, ExternalLink, Flame, Heart, Pencil, PencilOff, Settings, Shield } from "@lucide/svelte";
  import type { Snippet } from "svelte";
  import type { EntityDetailCard } from "$lib/entities/entity-detail";
  import EntityActionButton from "./EntityActionButton.svelte";
  import EntityMetadataProtection from "./EntityMetadataProtection.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import { isWanted } from "$lib/api/capabilities";
  import { acquisitionStatusDisplay } from "$lib/requests/acquisition-status-display";
  import type { EntityDetailActionButton, EntityDetailProps } from "./entity-detail-types";

  interface Props {
    actionButtons: EntityDetailActionButton[];
    managementMenuLabel?: string;
    canEdit: boolean;
    cancelEditActionLabel: string;
    card: EntityDetailCard;
    editActionLabel: string;
    editing: boolean;
    heroBadges?: Snippet;
    groupHeroControls?: boolean;
    isFavorite: boolean;
    isNsfw: boolean;
    isOrganized: boolean;
    onCancelEdit: () => void;
    onFavoriteToggle?: EntityDetailProps["onFavoriteToggle"];
    onOrganizedToggle?: EntityDetailProps["onOrganizedToggle"];
    onRatingChange?: EntityDetailProps["onRatingChange"];
    onStartEdit: () => void;
    ratingBusy: boolean;
    savingEdit: boolean;
    showFlagActions: boolean;
    wantedStatus?: EntityDetailProps["wantedStatus"];
  }

  let {
    actionButtons,
    managementMenuLabel,
    canEdit,
    cancelEditActionLabel,
    card,
    editActionLabel,
    editing,
    heroBadges,
    groupHeroControls = false,
    isFavorite,
    isNsfw,
    isOrganized,
    onCancelEdit,
    onFavoriteToggle,
    onOrganizedToggle,
    onRatingChange,
    onStartEdit,
    ratingBusy,
    savingEdit,
    showFlagActions,
    wantedStatus,
  }: Props = $props();

  const session = useSession();
  let protection = $state<ReturnType<typeof EntityMetadataProtection>>();
  const showProtection = $derived(canEdit && !editing && session.isAdmin);
  const providerIdentityLabel = $derived(card.providerIdentity?.pluginId ?? "");
  const wanted = $derived(isWanted(card.entity.capabilities));
  const acquisitionStatus = $derived(acquisitionStatusDisplay(
    wantedStatus === undefined ? card.posterCard?.wantedStatus : wantedStatus,
  ));
  const providerIdentityTitle = $derived.by(() => {
    const identity = card.providerIdentity;
    if (!identity) return "";
    return `Metadata and monitoring source: ${identity.pluginId}, ${identity.identityNamespace} ID ${identity.identityValue}`;
  });

</script>

{#snippet rating()}
  {#if card.rating}
    <div class="rating-row" role="group" aria-label="Rating">
      <StarRatingPicker size={groupHeroControls ? "default" : "detail-icon"} value={card.rating.value} max={card.rating.max} disabled={ratingBusy || !onRatingChange} onChange={onRatingChange} ariaLabelPrefix="Rate" compactLabels />
    </div>
  {/if}
{/snippet}

{#if !groupHeroControls}{@render rating()}{/if}

{#if wanted || card.providerIdentity || heroBadges}
  <div class="position-badges">
    {#if wanted}
      {@const StatusIcon = acquisitionStatus.icon}
      <Badge variant="outline" aria-label={`Acquisition status: ${acquisitionStatus.label}`}>
        <StatusIcon data-icon="inline-start" aria-hidden="true" />
        {acquisitionStatus.label}
      </Badge>
    {/if}
    {#if card.providerIdentity}
      {#if card.providerIdentity.url}
        <a
          href={card.providerIdentity.url}
          target="_blank"
          rel="noopener noreferrer"
          class={cn(buttonVariants({ variant: "outline", size: "detail" }), "min-w-0 max-w-full")}
          title={providerIdentityTitle}
          aria-label={`${providerIdentityTitle}. Opens provider in a new tab.`}
        >
          <span class="truncate">{providerIdentityLabel}</span>
          <ExternalLink data-icon="inline-end" aria-hidden="true" />
        </a>
      {:else}
        <Badge
          variant="outline"
          title={providerIdentityTitle}
          aria-label={providerIdentityTitle}
        >
          <span class="truncate">{providerIdentityLabel}</span>
        </Badge>
      {/if}
    {/if}
    {#if heroBadges}
      {@render heroBadges()}
    {/if}
  </div>
{/if}

{#if showFlagActions || canEdit || actionButtons.length > 0 || (groupHeroControls && card.rating)}
  <div class="action-row" class:grouped={groupHeroControls}>
    {#if groupHeroControls}{@render rating()}{/if}
    <div class="action-badges">
      {#if showFlagActions}
        <ToggleButton variant="outline" size="detail-icon" class="data-[state=on]:text-error-text" bind:pressed={() => isFavorite, () => onFavoriteToggle?.()} disabled={!onFavoriteToggle} aria-label={isFavorite ? "Remove from favorites" : "Add to favorites"}
        >
          <Heart class="size-detail-icon" />
        </ToggleButton>

        {#if isNsfw}
          <Badge variant="error" aria-label="NSFW">
            <Flame /> NSFW
          </Badge>
        {/if}

        <ToggleButton variant="outline" size="detail-icon" class="data-[state=on]:text-success-text" bind:pressed={() => isOrganized, () => onOrganizedToggle?.()} disabled={!onOrganizedToggle} aria-label={isOrganized ? "Mark as unorganized" : "Mark as organized"}
        >
          <CheckCircle class="size-detail-icon" />
        </ToggleButton>
      {/if}
    </div>

    {#if canEdit || actionButtons.length > 0}
      <div class="action-group">
        {#if canEdit}
          {#if editing}
            <EntityActionButton
              label="Editing"
              icon={PencilOff}
              active
              disabled={savingEdit}
              ariaLabel={cancelEditActionLabel}
              onClick={onCancelEdit}
            />
          {:else}
            <EntityActionButton
              label="Edit"
              icon={Pencil}
              ariaLabel={editActionLabel}
              onClick={onStartEdit}
            />
          {/if}
        {/if}
        {#if showProtection}
          {#key card.entity.id}
            <EntityMetadataProtection bind:this={protection} entityId={card.entity.id} showTrigger={!managementMenuLabel} />
          {/key}
        {/if}
        {#if managementMenuLabel && (showProtection || actionButtons.length)}
          <DropdownMenu.Root>
            <DropdownMenu.Trigger
              title={managementMenuLabel}
              aria-label={managementMenuLabel}
              class={buttonVariants({ variant: "outline", size: "detail-icon" })}
            >
              <Settings />
            </DropdownMenu.Trigger>
            <DropdownMenu.Content align="end">
              {#if showProtection}
                <DropdownMenu.Item onSelect={() => void protection?.show()}>
                  <Shield />Metadata protection
                </DropdownMenu.Item>
              {/if}
              {#each actionButtons as action (action.id)}
                {@const Icon = action.icon}
                {#if action.href && !action.disabled}
                  <DropdownMenu.Item>
                    {#snippet child({ props })}
                      <a {...props} href={action.href} aria-label={action.ariaLabel ?? action.label}>
                        <Icon />{action.label}
                      </a>
                    {/snippet}
                  </DropdownMenu.Item>
                {:else}
                  {#if action.variant === "danger"}<DropdownMenu.Separator />{/if}
                  <DropdownMenu.Item
                    disabled={action.disabled}
                    variant={action.variant === "danger" ? "destructive" : "default"}
                    aria-label={action.ariaLabel ?? action.label}
                    onSelect={() => void action.onClick?.()}
                  >
                    <Icon class={action.iconClass} />{action.label}
                  </DropdownMenu.Item>
                {/if}
              {/each}
            </DropdownMenu.Content>
          </DropdownMenu.Root>
        {/if}
        {#each managementMenuLabel ? [] : actionButtons as action (action.id)}
          {#if action.href && !action.disabled}
            <EntityActionButton
              label={action.label}
              icon={action.icon}
              href={action.href}
              active={action.active}
              variant={action.variant ?? "default"}
              iconClass={action.iconClass}
              iconFill={action.iconFill}
              ariaLabel={action.ariaLabel ?? action.label}
              title={action.title ?? action.ariaLabel ?? action.label}
            />
          {:else if action.disabled && action.disabledHint}
            <span class="entity-action-flyout-host">
              <EntityActionButton
                label={action.label}
                icon={action.icon}
                muted
                ariaDisabled
                variant={action.variant ?? "default"}
                iconClass={action.iconClass}
                iconFill={action.iconFill}
                ariaLabel={action.ariaLabel ?? action.label}
              />
              <span class="entity-action-flyout" role="tooltip">{action.disabledHint}</span>
            </span>
          {:else}
            <EntityActionButton
              label={action.label}
              icon={action.icon}
              active={action.active}
              variant={action.variant ?? "default"}
              disabled={action.disabled}
              iconClass={action.iconClass}
              iconFill={action.iconFill}
              ariaLabel={action.ariaLabel ?? action.label}
              title={action.title ?? action.ariaLabel ?? action.label}
              onClick={action.onClick}
            />
          {/if}
        {/each}
      </div>
    {/if}
  </div>
{/if}

<style>
  .rating-row {
    display: flex;
    gap: var(--spacing-control-gap-sm);
  }



  .position-badges {
    display: flex;
    align-items: center;
    gap: var(--spacing-detail-gap);
    flex-wrap: wrap;
  }

  .action-row {
    display: flex;
    flex-wrap: wrap;
    align-items: flex-start;
    justify-content: space-between;
    gap: var(--spacing-detail-gap);
    width: 100%;
  }

  .action-row.grouped {
    justify-content: flex-start;
    align-items: center;
  }

  .action-badges {
    display: flex;
    align-items: center;
    gap: var(--spacing-detail-gap);
  }

  .action-group {
    display: flex;
    flex: 1 1 auto;
    flex-wrap: wrap;
    min-width: 0;
    align-items: center;
    justify-content: flex-end;
    gap: var(--spacing-detail-gap);
    margin-left: auto;
  }

  @media (max-width: 767px) {
    .rating-row { grid-column: var(--detail-text-column, 2); grid-row: 3; min-width: 0; }
    .position-badges {
      grid-column: var(--detail-text-column, 2);
      grid-row: 4;
      justify-self: stretch;
      justify-content: flex-start;
      width: 100%;
    }
    .action-row {
      grid-column: 1 / -1;
      grid-row: 5;
      flex-direction: column;
      align-items: stretch;
      gap: var(--spacing-detail-gap);
      margin-top: var(--spacing-detail-gap);
    }
    .action-badges { justify-self: start; }
    .action-group {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: var(--spacing-detail-gap);
      width: 100%;
      margin-left: 0;
    }
    .action-group :global(.entity-detail-action),
    .action-group :global(.entity-action-flyout-host) { width: 100%; min-width: 0; }
    .action-group > :global(:last-child:nth-child(odd)) { grid-column: 1 / -1; }
  }
  @media (max-width: 480px) {
    .rating-row, .position-badges { grid-column: 1 / -1; }
  }
</style>
