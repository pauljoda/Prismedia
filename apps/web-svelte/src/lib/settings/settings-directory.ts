import type { SettingsCatalogResponse, SettingDescriptor, SettingsGroup } from "$lib/api/settings";
import { findSettingsGroup, settingKeys, type SettingKey } from "./app-settings";
import { SETTING_SECTION, settingsCategories, type SettingsSection, type SettingsSectionId } from "./settings-section-catalog";

// These sections render every control in a group. Use the same ordered groups for
// the editor and directory so additions to the server catalog stay discoverable.
const editorGroups: Partial<Record<SettingsSectionId, SettingKey[]>> = {
  [SETTING_SECTION.generation]: [
    settingKeys.scanIntervalMinutes,
    settingKeys.collectionsAutoRefreshEnabled,
    settingKeys.taxonomyRemoveOrphanTags,
    settingKeys.generationAutoGenerateMetadata,
    settingKeys.jobsBackgroundConcurrency,
  ],
  [SETTING_SECTION.playback]: [settingKeys.playbackDefaultMode, settingKeys.hlsTranscoderProfile],
};

export function editorSettingsGroups(catalog: SettingsCatalogResponse | null, id: SettingsSectionId): SettingsGroup[] {
  return (editorGroups[id] ?? [])
    .map(key => findSettingsGroup(catalog, key.split(".")[0]))
    .filter((group): group is SettingsGroup => !!group?.settings.length);
}

// Custom editors expose a subset of the catalog. Never link to unrendered settings.
const customControls: Partial<Record<SettingsSectionId, SettingKey[]>> = {
  [SETTING_SECTION.assistant]: [
    settingKeys.upgradeSignalsDialogueBalance, settingKeys.upgradeSignalsDialogueTrials, settingKeys.upgradeSignalsVideoBitrate,
    settingKeys.upgradeSignalsRuntime, settingKeys.upgradeSignalsLanguageTags,
  ],
  [SETTING_SECTION.acquisition]: [settingKeys.acquisitionPreferredProtocol],
  [SETTING_SECTION.transcodeCache]: [settingKeys.hlsMaxCacheSizeGb],
  [SETTING_SECTION.autoIdentify]: [
    settingKeys.identifyDefaultProviders, settingKeys.autoIdentifyEnabled, settingKeys.autoIdentifyEntityKinds,
    settingKeys.autoIdentifyProviders, settingKeys.autoIdentifyConfidenceThreshold, settingKeys.autoIdentifyUnorganizedOnly,
  ],
  [SETTING_SECTION.subtitles]: [
    settingKeys.subtitlesAutoDownloadEnabled, settingKeys.subtitlesAutoDownloadLanguages,
    settingKeys.subtitlesAutoDownloadMinimumConfidence, settingKeys.subtitlesAutoEnable,
    settingKeys.subtitlesPreferredLanguages, settingKeys.subtitlesStyle, settingKeys.subtitlesFontScale,
    settingKeys.subtitlesPositionPercent, settingKeys.subtitlesOpacity,
  ],
};

function normalize(text: string) {
  return text.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase().trim();
}

function indexedControl(setting: SettingDescriptor) {
  return {
    key: setting.key,
    label: setting.label,
    terms: normalize([setting.label, setting.description, ...setting.options.map(option => option.label)].join(" ")),
  };
}

export type DirectoryIndex = Map<SettingsSectionId, ReturnType<typeof indexedControl>[]>;

/** Keep only public labels, help text and option names. Never index values or defaults. */
export function indexSettings(catalog: SettingsCatalogResponse): DirectoryIndex {
  const index: DirectoryIndex = new Map();
  const byKey = new Map(catalog.groups.flatMap(group => group.settings.map(setting => [setting.key, setting] as const)));
  for (const id of Object.values(SETTING_SECTION)) {
    const custom = customControls[id];
    const controls = custom
      ? custom.map(key => byKey.get(key)).filter((setting): setting is SettingDescriptor => !!setting)
      : editorSettingsGroups(catalog, id).flatMap(group => group.settings)
          .filter(setting => setting.key !== settingKeys.hlsMaxCacheSizeGb);
    index.set(id, controls.map(indexedControl));
  }
  return index;
}

export function searchSettings(sections: SettingsSection[], index: DirectoryIndex, query: string) {
  const words = normalize(query).split(/\s+/).filter(Boolean);
  return Object.values(settingsCategories).flatMap(category => {
    const entries = sections.filter(section => section.category === category).flatMap(section => {
      const title = normalize(section.title);
      const summary = normalize([section.title, section.description, section.keywords].join(" "));
      const matches = !words.length ? [] : (index.get(section.id) ?? []).filter(control =>
        words.some(word => control.terms.includes(word)) &&
        words.every(word => control.terms.includes(word) || title.includes(word)),
      );
      return matches.length || words.every(word => summary.includes(word)) ? [{ section, matches }] : [];
    });
    return entries.length ? [{ category, entries }] : [];
  });
}

export function matchesSetting(setting: SettingDescriptor, query: string): boolean {
  const { terms } = indexedControl(setting);
  return normalize(query).split(/\s+/).every(word => terms.includes(word));
}
