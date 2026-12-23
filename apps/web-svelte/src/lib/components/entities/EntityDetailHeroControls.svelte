<script lang="ts">
  import { Badge, buttonVariants, cn, DropdownMenu, ToggleButton } from "@prismedia/ui-svelte";
  import StarRatingPicker from "../StarRatingPicker.svelte";
  import { CheckCircle, ExternalLink, Flame, Heart, Pencil, PencilOff, Settings, Shield } from "@lucide/svelte";
  import type { Snippet } from "svelte";
  import type { EntityDetailCard } from "$lib/entities/entity-detail";
  import EntityActionButton from "./EntityActionButton.svelte";
  import EntityMetadataProtection from "./EntityMetadataProtection.svelte";
  import { useSession } from "$lib/stores/session.svelte";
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
  }: Props = $props();

  const session = useSession();
  let protection = $state<ReturnType<typeof EntityMetadataProtection>>();
  const showProtection = $derived(canEdit && !editing && session.isAdmin);
  const startsEdit = $derived(canEdit && !editing);
  const managementCount = $derived(actionButtons.length + (showProtection ? 1 : 0));
  /** Upkeep stays behind one menu, so playing, rating and favouriting lead. A lone action needs no menu. */
  const usesMenu = $derived(managementCount > 0 && (!!managementMenuLabel || startsEdit || managementCount > 1));
  const menuLabel = $derived(managementMenuLabel ?? "Manage");
  const providerIdentityLabel = $derived(card.providerIdentity?.pluginId ?? "");
  const providerIdentityTitle = $derived.by(() => {
    const identity = card.providerIdentity;
    if (!identity) return "";
    return `Metadata and monitoring source: ${identity.pluginId}, ${identity.identityNamespace} ID ${identity.identityValue}`;
  });

</script>

{#snippet rating()}
  {#if card.rating}
    <div class="rating-row" role="group" aria-label="Rating">
      <StarRatingPicker value={card.rating.value} max={card.rating.max} disabled={ratingBusy || !onRatingChange} onChange={onRatingChange} ariaLabelPrefix="Rate" compactLabels />
    </div>
  {/if}
{/snippet}

{#if card.providerIdentity || heroBadges}
  <div class="position-badges">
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

{#if showFlagActions || canEdit || actionButtons.length > 0 || card.rating}
  <div class="action-row">
    {@render rating()}
    <div class="action-badges">
      {#if showFlagActions}
        <ToggleButton variant="outline" size="detail-icon" class="data-[state=on]:bg-surface-3 data-[state=on]:text-error-text hover:data-[state=on]:bg-surface-4" bind:pressed={() => isFavorite, () => onFavoriteToggle?.()} disabled={!onFavoriteToggle} aria-label={isFavorite ? "Remove from favorites" : "Add to favorites"}
        >
          <Heart class="size-detail-icon group-data-[state=on]/toggle:fill-current" />
        </ToggleButton>

        {#if isNsfw}
          <Badge variant="error" aria-label="NSFW">
            <Flame /> NSFW
          </Badge>
        {/if}

        <ToggleButton variant="outline" size="detail-icon" class="data-[state=on]:bg-surface-3 data-[state=on]:text-success-text hover:data-[state=on]:bg-surface-4" bind:pressed={() => isOrganized, () => onOrganizedToggle?.()} disabled={!onOrganizedToggle} aria-label={isOrganized ? "Mark as unorganized" : "Mark as organized"}
        >
          <CheckCircle class="size-detail-icon group-data-[state=on]/toggle:fill-success/30" />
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
          {:else if !usesMenu}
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
            <EntityMetadataProtection bind:this={protection} entityId={card.entity.id} showTrigger={!usesMenu} />
          {/key}
        {/if}
        {#if usesMenu}
          <DropdownMenu.Root>
            <DropdownMenu.Trigger
              title={menuLabel}
              aria-label={menuLabel}
              class={buttonVariants({ variant: "outline", size: "detail-icon" })}
            >
              <Settings />
            </DropdownMenu.Trigger>
            <DropdownMenu.Content align="end">
              {#if startsEdit}
                <DropdownMenu.Item aria-label={editActionLabel} onSelect={onStartEdit}><Pencil />Edit</DropdownMenu.Item>
              {/if}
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
                    <Icon class={action.iconClass} />
                    <span class="grid">{action.label}{#if action.disabled && action.disabledHint}<small class="text-caption">{action.disabledHint}</small>{/if}</span>
                  </DropdownMenu.Item>
                {/if}
              {/each}
            </DropdownMenu.Content>
          </DropdownMenu.Root>
        {/if}
        {#each usesMenu ? [] : actionButtons as action (action.id)}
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
  .rating-row { display: flex; gap: var(--spacing-control-gap-sm); }
  .position-badges { display: flex; flex-wrap: wrap; align-items: center; gap: var(--spacing-detail-gap); }
  .action-row { container: actions / inline-size; display: flex; flex-wrap: wrap; align-items: center; gap: var(--spacing-detail-gap); min-width: 0; margin-top: 0.25rem; }
  .action-badges { display: flex; align-items: center; gap: var(--spacing-detail-gap); }
  .action-group { display: flex; flex-wrap: wrap; align-items: center; gap: var(--spacing-detail-gap); min-width: 0; }

  /* Where the names would push the actions onto a second line, they keep only their icon. */
  @container actions (max-width: 34rem) {
    .action-group :global(.entity-detail-action:has(svg)) { width: var(--spacing-detail-action); padding-inline: 0; }
    .action-group :global(.entity-detail-action:has(svg) > .truncate) { display: none; }
  }
</style>
