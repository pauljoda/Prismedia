<script lang="ts">
  import { settingTarget } from "$lib/settings/setting-target";
  import { onMount } from "svelte";
  import { Captions, Loader2, Search, Settings as SettingsIcon, ShieldUser } from "@lucide/svelte";
  import { Toggle, ToggleGroup, Dialog, Button, Field, Panel, StatusLed } from "@prismedia/ui-svelte";
  import {
    fetchLibraryConfig,
    fetchSettings,
    fetchLibraryRoots,
    updateSetting,
    type LibraryRoot,
    type SettingsCatalogResponse,
    type SettingValue,
  } from "$lib/api/settings";
  import {
    catalogToLibrarySettings,
    defaultLibrarySettings,
    findSetting,
    findSettingsGroup,
    replaceSetting,
    settingKeys,
    settingsInGroup,
    valueAsBoolean,
    valueAsString,
  } from "$lib/settings/app-settings";
  import { useSession } from "$lib/stores/session.svelte";
  import BackLink from "$lib/components/BackLink.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import SettingsHeader from "$lib/components/settings/SettingsHeader.svelte";
  import { editorSettingsGroups, matchesSetting } from "$lib/settings/settings-directory";
  import SettingsControl from "$lib/components/settings/SettingsControl.svelte";
  import WeightedTermListControl from "$lib/components/settings/WeightedTermListControl.svelte";
  import AcquisitionSection from "$lib/components/settings/AcquisitionSection.svelte";
  import UpgradeRecovery from "$lib/components/assistant/UpgradeRecovery.svelte";
  import AssistantSection from "$lib/components/settings/AssistantSection.svelte";
  import SettingsRow from "$lib/components/settings/SettingsRow.svelte";
  import AutoIdentifySection from "$lib/components/settings/AutoIdentifySection.svelte";
  import DatabaseBackupsSection from "$lib/components/settings/DatabaseBackupsSection.svelte";
  import DiagnosticsSection from "$lib/components/settings/DiagnosticsSection.svelte";
  import SubtitleAcquisitionSection from "$lib/components/settings/SubtitleAcquisitionSection.svelte";
  import TranscodeCacheSection from "$lib/components/settings/TranscodeCacheSection.svelte";
  import WatchedLibrariesSection from "$lib/components/settings/WatchedLibrariesSection.svelte";
  import SubtitleCaptionOverlay from "$lib/components/SubtitleCaptionOverlay.svelte";
  import type {
    SubtitleAppearance,
    SubtitleDisplayStyle,
  } from "$lib/player/subtitle-types";
  import {
    SETTING_SECTION,
    SETTINGS_SECTION_ACCESS,
    settingsSectionById,
    type SettingsSectionId,
  } from "$lib/settings/settings-section-catalog";

  type Props = {
    sectionId: SettingsSectionId | string;
  };

  let { sectionId }: Props = $props();

  const session = useSession();
  const settingsSectionsUsingLibraryConfig: readonly SettingsSectionId[] = [
    SETTING_SECTION.libraries,
    SETTING_SECTION.playback,
    SETTING_SECTION.subtitles,
    SETTING_SECTION.generation,
    SETTING_SECTION.autoIdentify,
    SETTING_SECTION.transcodeCache,
  ];

  const section = $derived(settingsSectionById(sectionId));
  const SectionIcon = $derived(section?.icon ?? SettingsIcon);
  let catalog = $state<SettingsCatalogResponse | null>(null);
  let roots = $state<LibraryRoot[]>([]);
  let filter = $state("");
  const upgradeSignals = $derived(findSettingsGroup(catalog, settingKeys.upgradeSignalsDialogueBalance.split(".")[0]));
  const editorGroups = $derived(section ? editorSettingsGroups(catalog, section.id) : []);
  const visibleKeys = $derived(new Set(editorGroups.flatMap(group =>
    group.settings.filter(setting => matchesSetting(setting, filter)).map(setting => setting.key),
  )));

  let savedMetadataStorageDedicated = $state(defaultLibrarySettings.metadataStorageDedicated);
  let pendingMetadataStorageDedicated = $state<boolean | null>(null);
  let message = $state<string | null>(null);
  let error = $state<string | null>(null);

  let metadataStorageDialogOpen = $state(false);
  let metadataStorageBusy = $state(false);

  const effectiveSettings = $derived(catalogToLibrarySettings(catalog));
  const subtitleAppearance = $derived<SubtitleAppearance>({
    style: normalizeSubtitleStyle(effectiveSettings.subtitleStyle),
    fontScale: effectiveSettings.subtitleFontScale,
    positionPercent: effectiveSettings.subtitlePositionPercent,
    opacity: effectiveSettings.subtitleOpacity,
  });

  // Subtitle settings split into behavior (rows) and appearance (left column)
  const subtitleBehaviorKeys: readonly string[] = [settingKeys.subtitlesAutoEnable];
  const subtitleAppearanceKeys: readonly string[] = [
    settingKeys.subtitlesStyle,
    settingKeys.subtitlesFontScale,
    settingKeys.subtitlesPositionPercent,
    settingKeys.subtitlesOpacity,
  ];
  const subtitleBehavior = $derived(
    settingsInGroup(catalog, "subtitles").filter((s) => subtitleBehaviorKeys.includes(s.key)),
  );
  const subtitlePreferenceTermsSetting = $derived(
    findSetting(catalog, settingKeys.subtitlesPreferredLanguages),
  );
  const subtitleAppearanceSettings = $derived(
    settingsInGroup(catalog, "subtitles").filter((s) => subtitleAppearanceKeys.includes(s.key)),
  );

  // Subtitle style setting needs custom rendering
  const subtitleStyleSetting = $derived(findSetting(catalog, settingKeys.subtitlesStyle));
  const subtitleAppearanceSliders = $derived(
    subtitleAppearanceSettings.filter((s) => s.key !== settingKeys.subtitlesStyle),
  );

  onMount(() => void loadConfig());

  function normalizeSubtitleStyle(value: string): SubtitleDisplayStyle {
    if (value === "classic" || value === "outline") return value;
    return "stylized";
  }

  function canOpenSection(): boolean {
    if (!section || !session.canManageServer) return false;
    if (section.access === SETTINGS_SECTION_ACCESS.admin) return session.isAdmin;
    return true;
  }

  function sectionNeedsLibraryConfig(): boolean {
    if (!section) return false;
    return settingsSectionsUsingLibraryConfig.includes(section.id);
  }

  function metadataStorageValueFrom(source: SettingsCatalogResponse | null): boolean {
    return valueAsBoolean(
      findSetting(source, settingKeys.generationMetadataStorageDedicated)?.value,
      defaultLibrarySettings.metadataStorageDedicated,
    );
  }

  function flashMessage(m: string, ms = 2000) {
    message = m;
    setTimeout(() => {
      if (message === m) message = null;
    }, ms);
  }

  function setError(m: string | null) {
    error = m;
  }

  async function loadConfig() {
    if (!canOpenSection()) return;
    try {
      if (session.isAdmin && section?.id === SETTING_SECTION.assistant) {
        catalog = await fetchSettings();
      } else if (session.isAdmin && sectionNeedsLibraryConfig()) {
        const response = await fetchLibraryConfig();
        catalog = response.settings;
        roots = response.roots;
        savedMetadataStorageDedicated = metadataStorageValueFrom(response.settings);
      } else if (section?.id === SETTING_SECTION.libraries) {
        // Library creators manage only their own roots; the settings catalog is admin-only.
        roots = await fetchLibraryRoots();
      }
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to load settings");
    }
  }

  function applyLocalSettingValue(key: string, value: SettingValue) {
    const current = findSetting(catalog, key);
    if (!current) return;
    catalog = replaceSetting(catalog, {
      ...current,
      value,
      isDefault: value === current.defaultValue,
    });
  }

  let savingAi = $state(false);
  async function toggleAi(enabled: boolean) {
    if (savingAi) return;
    savingAi = true;
    try {
      await updateSetting(settingKeys.assistantEnabled, enabled);
      if (!enabled) session.disableAi();
      await session.refreshAi();
      setError(null);
    } catch {
      setError("Couldn’t change AI availability.");
    } finally {
      savingAi = false;
    }
  }

  async function autoSaveSetting(key: string, value: SettingValue): Promise<boolean> {
    try {
      const updated = await updateSetting(key, value);
      catalog = replaceSetting(catalog, updated);
      if (key === settingKeys.generationMetadataStorageDedicated) {
        savedMetadataStorageDedicated = valueAsBoolean(updated.value, savedMetadataStorageDedicated);
      }
      setError(null);
      flashMessage("Setting saved.");
      return true;
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to save setting");
      await loadConfig();
      return false;
    }
  }

  function handleSettingCommit(key: string, value: SettingValue) {
    if (
      key === settingKeys.generationMetadataStorageDedicated &&
      typeof value === "boolean"
    ) {
      handleMetadataStorageToggle(value);
      return;
    }
    void autoSaveSetting(key, value);
  }

  function handleMetadataStorageToggle(checked: boolean) {
    if (checked === savedMetadataStorageDedicated) return;
    pendingMetadataStorageDedicated = checked;
    applyLocalSettingValue(settingKeys.generationMetadataStorageDedicated, checked);
    metadataStorageDialogOpen = true;
  }

  function revertMetadataStorageToggle() {
    applyLocalSettingValue(
      settingKeys.generationMetadataStorageDedicated,
      savedMetadataStorageDedicated,
    );
    pendingMetadataStorageDedicated = null;
  }

  function closeMetadataStorageDialogCancel() {
    metadataStorageDialogOpen = false;
    revertMetadataStorageToggle();
  }

  function handleMetadataStorageDialogKeydown(event: KeyboardEvent) {
    if (metadataStorageDialogOpen && event.key === "Escape" && !metadataStorageBusy) {
      closeMetadataStorageDialogCancel();
    }
  }

  async function confirmMetadataStorageLeaveInPlace() {
    if (pendingMetadataStorageDedicated === null) return;
    metadataStorageBusy = true;
    setError(null);
    try {
      const saved = await autoSaveSetting(
        settingKeys.generationMetadataStorageDedicated,
        pendingMetadataStorageDedicated,
      );
      if (saved) {
        pendingMetadataStorageDedicated = null;
        metadataStorageDialogOpen = false;
        flashMessage("Setting saved.", 2500);
      }
    } finally {
      metadataStorageBusy = false;
    }
  }

  async function confirmMetadataStorageMoveFiles() {
    if (pendingMetadataStorageDedicated === null) return;
    metadataStorageBusy = true;
    setError(null);
    try {
      const saved = await autoSaveSetting(
        settingKeys.generationMetadataStorageDedicated,
        pendingMetadataStorageDedicated,
      );
      if (saved) {
        pendingMetadataStorageDedicated = null;
        metadataStorageDialogOpen = false;
        flashMessage(
          "Setting saved. Moving existing preview files will return with the media pipeline.",
          6000,
        );
      }
    } finally {
      metadataStorageBusy = false;
    }
  }
</script>

<svelte:head>
  <title>{section?.title ?? "Settings"} · Settings · Prismedia</title>
</svelte:head>

<svelte:document onkeydown={handleMetadataStorageDialogKeydown} />

{#if !session.canManageServer}
  <StatePlaceholder
    icon={ShieldUser}
    title="Settings access required"
    description="Ask an administrator for access to manage server settings or libraries."
  />
{:else if !section}
  <StatePlaceholder
    icon={SettingsIcon}
    title="Settings section not found"
    description="Return to Settings to choose an available section."
  />
{:else if section.access === SETTINGS_SECTION_ACCESS.admin && !session.isAdmin}
  <StatePlaceholder
    icon={ShieldUser}
    title="Administrator access required"
    description="Ask an administrator to manage this settings section."
  />
{:else}
<div class="settings-editor min-w-0 space-y-5">
  <div class="space-y-2">
    <BackLink fallback="/settings" label="Settings" variant="text" />
    <SettingsHeader
      title={section.title}
      icon={SectionIcon}
      searchLabel={editorGroups.length ? "Filter settings" : undefined}
      bind:query={filter}
    />
  </div>

  <!-- Toast messages -->
  {#if error}
    <div class="surface-panel border-l-2 border-status-error px-4 py-2.5 text-sm text-status-error-text">
      {error}
    </div>
  {/if}
  {#if message && !error}
    <div class="surface-panel border-l-2 border-status-success px-4 py-2.5 text-sm text-status-success-text">
      {message}
    </div>
  {/if}

  {#if section.id === SETTING_SECTION.libraries}
    <WatchedLibrariesSection
      bind:roots
      onRootsChanged={loadConfig}
      onError={setError}
      onMessage={flashMessage}
    />
  {:else if section.id === SETTING_SECTION.acquisition}
    <!-- ── Acquisition ── -->
    <AcquisitionSection onError={setError} onMessage={flashMessage} />
  {:else if section.id === SETTING_SECTION.playback || section.id === SETTING_SECTION.generation}
    {#if !catalog && !error}
      <StatePlaceholder icon={SectionIcon} title="Loading settings" busy />
    {:else if catalog && !visibleKeys.size}
      <StatePlaceholder icon={Search} title="No matching settings">
        {#if filter}
          <Button variant="secondary" onclick={() => filter = ""}>Clear filter</Button>
        {/if}
      </StatePlaceholder>
    {/if}
    <!-- Filtering changes visibility only. Keep each editor and its draft mounted. -->
    {#each editorGroups as group (group.key)}
      <section class="space-y-2.5" hidden={!group.settings.some(setting => visibleKeys.has(setting.key))}>
        <h2 class="text-kicker text-text-secondary">{group.label}</h2>
        <Panel class="px-4">
          <Field.Group class="gap-0 divide-y divide-border-subtle">
            {#each group.settings as setting (setting.key)}
              <div hidden={!visibleKeys.has(setting.key)}>
                <SettingsControl {setting} onCommit={handleSettingCommit} />
              </div>
            {/each}
          </Field.Group>
        </Panel>
      </section>
    {/each}
  {:else if section.id === SETTING_SECTION.subtitles}
    <!-- ── Subtitles ── -->
    <SubtitleAcquisitionSection
      {catalog}
      onCommit={handleSettingCommit}
      onError={(subtitleError) => setError(subtitleError)}
      onMessage={flashMessage}
    />
    <Panel>
      <div class="p-5 space-y-5">
        <div class="flex items-center gap-2.5">
          <Captions class="settings-section-icon h-4 w-4" />
          <div>
            <h2 class="text-kicker text-text-primary">Subtitles</h2>
            <p class="text-caption text-text-muted">
              Caption behavior and appearance defaults for video playback
            </p>
          </div>
        </div>

        <!-- Behavior rows: auto-enable + language -->
        <div class="divide-y divide-border-subtle px-1">
          {#each subtitleBehavior as setting (setting.key)}
            <SettingsControl {setting} onCommit={handleSettingCommit} />
          {/each}
          {#if subtitlePreferenceTermsSetting}
            <div {@attach settingTarget(settingKeys.subtitlesPreferredLanguages)}>
              <WeightedTermListControl
                setting={subtitlePreferenceTermsSetting}
                onSave={autoSaveSetting}
              />
            </div>
          {/if}
        </div>

        <!-- Appearance: style controls left, preview right -->
        <div class="grid gap-5 lg:grid-cols-2">
          <!-- Left: style + sliders -->
          <div class="space-y-4">
            <!-- Style selector (expressive buttons) -->
            {#if subtitleStyleSetting}
              <div {@attach settingTarget(settingKeys.subtitlesStyle)}>
                <div class="text-label text-text-muted mb-2">{subtitleStyleSetting.label}</div>
                <ToggleGroup.Root type="single" bind:value={() => valueAsString(subtitleStyleSetting.value), value => { if (value) handleSettingCommit(subtitleStyleSetting.key, value); }} aria-label={subtitleStyleSetting.label} variant="outline" class="grid grid-cols-3 gap-2">
                  {#each subtitleStyleSetting.options as option (option.value)}
                    <ToggleGroup.Item value={option.value} class="h-auto flex-col items-start whitespace-normal p-2.5 text-left">
                      <span class="block text-caption font-medium">
                        {option.label}
                      </span>
                      {#if option.description}
                        <span class="mt-0.5 block text-caption leading-snug text-text-muted">
                          {option.description}
                        </span>
                      {/if}
                    </ToggleGroup.Item>
                  {/each}
                </ToggleGroup.Root>
              </div>
            {/if}

            <!-- Sliders: font scale, position, opacity -->
            <div class="divide-y divide-border-subtle">
              {#each subtitleAppearanceSliders as setting (setting.key)}
                <SettingsControl {setting} onCommit={handleSettingCommit} />
              {/each}
            </div>
          </div>

          <!-- Right: live preview -->
          <div class="space-y-2">
            <div class="text-label text-text-muted">Preview</div>
            <div class="relative aspect-video w-full overflow-hidden rounded-md shadow-card">
              <div
                class="absolute inset-0 bg-paper-sky-mid"
              ></div>
              <SubtitleCaptionOverlay
                text="This is how your subtitles will look."
                appearance={subtitleAppearance}
                alwaysVisible
              />
            </div>
          </div>
        </div>
      </div>
    </Panel>
  {:else if section.id === SETTING_SECTION.autoIdentify}
    <!-- ── Auto Identify ── -->
    <AutoIdentifySection {catalog} onCommit={handleSettingCommit} />
  {:else if section.id === SETTING_SECTION.transcodeCache}
    <!-- ── Transcode Cache ── -->
    <TranscodeCacheSection {catalog} onCommit={handleSettingCommit} />
  {:else if section.id === SETTING_SECTION.databaseBackups}
    <!-- ── Database Backups ── -->
    <DatabaseBackupsSection />
  {:else if section.id === SETTING_SECTION.diagnostics}
    <!-- ── Diagnostics ── -->
    <DiagnosticsSection />
  {:else if section.id === SETTING_SECTION.assistant}
    <section class="space-y-2.5">
      <h2 class="text-kicker text-text-secondary">Server</h2>
      <Panel class="px-4">
        <SettingsRow label="Enable AI" for="assistant-enabled" descriptionId="assistant-enabled-description"
          description="Turns Assistant off for everyone and pauses AI cleanup and series upgrades. Conversations, models and plans stay saved.">
          {#if session.ai}
            <Toggle id="assistant-enabled" ariaLabel="Enable AI" ariaDescribedby="assistant-enabled-description"
              checked={session.ai.enabled} disabled={savingAi} onchange={toggleAi} />
          {:else if session.aiError}
            <Button variant="secondary" size="sm" onclick={() => session.refreshAi()}>Retry</Button>
          {/if}
        </SettingsRow>
      </Panel>
    </section>
    {#if session.ai?.enabled}
      {#if upgradeSignals}
        <section class="space-y-2.5">
          <h2 class="text-kicker text-text-secondary">{upgradeSignals.label}</h2>
          <p class="text-sm text-text-secondary">{upgradeSignals.description} File safety checks always apply.</p>
          <Panel class="px-4">
            <Field.Group class="gap-0 divide-y divide-border-subtle">
              {#each upgradeSignals.settings as setting (setting.key)}
                <SettingsControl {setting} onCommit={handleSettingCommit} />
              {/each}
            </Field.Group>
          </Panel>
        </section>
      {/if}
      <AssistantSection />
    {/if}
    {#if session.ai && !session.ai.upgradeReady}
      <UpgradeRecovery />
    {/if}
  {/if}
</div>

<!-- Metadata storage relocation dialog -->
{#if metadataStorageDialogOpen}
  <Dialog open={metadataStorageDialogOpen} onClose={closeMetadataStorageDialogCancel} dismissible={!metadataStorageBusy}
    ariaLabel="Relocate existing video assets?" class="w-full max-w-md sm:max-w-md gap-4 p-6">

      <h3 class="text-base font-heading font-semibold text-text-primary">
        Relocate existing video assets?
      </h3>
      <p class="text-caption leading-relaxed text-text-muted">
        You changed where new thumbnails, preview clips, sprites, and trickplay files are
        stored. Move files that are already on disk to the new location, or leave them in place.
      </p>
      <div class="flex flex-col gap-2">
        <Button
          type="button"
          variant="primary"
          disabled={metadataStorageBusy}
          onclick={() => void confirmMetadataStorageMoveFiles()}
          class="w-full gap-2 px-3.5 py-2.5 text-[0.75rem]"
        >
          {#if metadataStorageBusy}
            <StatusLed status="accent" size="sm" pulse />
            <Loader2
              class="h-4 w-4 animate-spin text-accent-300"
            />
          {/if}
          Move existing files
        </Button>
        <Button
          type="button"
          variant="secondary"
          disabled={metadataStorageBusy}
          onclick={() => void confirmMetadataStorageLeaveInPlace()}
          class="no-lift w-full border-border-subtle bg-surface-2/40 px-3.5 py-2.5 text-[0.75rem] text-text-secondary hover:border-border-accent/25"
        >
          Leave files in place
        </Button>
        <Button
          type="button"
          variant="ghost"
          disabled={metadataStorageBusy}
          onclick={closeMetadataStorageDialogCancel}
          class="h-auto w-full px-3.5 py-2 text-caption"
        >
          Cancel
        </Button>
      </div>
  </Dialog>
{/if}
{/if}

<style>
  .settings-editor :global([data-setting-target]) {
    position: relative;
    border-radius: var(--radius-sm);
    background-color: var(--color-surface-2);
    box-shadow: 0 0 0 4px var(--color-surface-2);
    outline-offset: 4px;
  }

  .settings-editor :global([data-setting-target])::before {
    content: "";
    position: absolute;
    inset-block: 0.375rem;
    inset-inline-start: -0.625rem;
    width: 3px;
    border-radius: var(--radius-xs);
    background: var(--color-text-primary);
  }

  .settings-editor :global(.settings-section-icon) {
    color: var(--color-text-secondary);
  }
</style>
