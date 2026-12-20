import type { Component } from "svelte";
import {
  Archive,
  Bot,
  Captions,
  Film,
  FolderOpen,
  HardDrive,
  ScanSearch,
  Plug,
  Send,
  Settings2,
  Sparkles,
  UsersRound,
  Wrench,
} from "@lucide/svelte";
import { PRISM_MATERIAL_SPECTRUM } from "$lib/entities/entity-accent";

export const SETTING_SECTION = {
  libraries: "libraries",
  users: "users",
  acquisition: "acquisition",
  connections: "connections",
  playback: "playback",
  subtitles: "subtitles",
  generation: "generation",
  autoIdentify: "auto-identify",
  transcodeCache: "transcode-cache",
  databaseBackups: "database-backups",
  diagnostics: "diagnostics",
  assistant: "assistant",
} as const;

export type SettingsSectionId = (typeof SETTING_SECTION)[keyof typeof SETTING_SECTION];

export const SETTINGS_SECTION_ACCESS = {
  manager: "manager",
  admin: "admin",
} as const;

export type SettingsSectionAccess = (typeof SETTINGS_SECTION_ACCESS)[keyof typeof SETTINGS_SECTION_ACCESS];

export const settingsCategories = {
  library: "Library & metadata",
  player: "Playback & streaming",
  server: "Server & access",
} as const;

export type SettingsSection = {
  category: (typeof settingsCategories)[keyof typeof settingsCategories];
  keywords: string;
  id: SettingsSectionId;
  title: string;
  description: string;
  href: string;
  icon: Component<Record<string, unknown>>;
  accent: string;
  access: SettingsSectionAccess;
};

const icon = (component: Component<Record<string, unknown>>) => component;

export const settingsSections: readonly SettingsSection[] = [
  {
    id: SETTING_SECTION.libraries,
    title: "Watched Libraries",
    category: settingsCategories.library,
    description: "Mounted folders, media types and access",
    keywords: "roots storage permissions paths",
    href: "/settings/libraries",
    icon: icon(FolderOpen as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.red,
    access: SETTINGS_SECTION_ACCESS.manager,
  },
  {
    id: SETTING_SECTION.users,
    title: "Users",
    category: settingsCategories.server,
    description: "Accounts, passwords and library grants",
    keywords: "NSFW permissions roles",
    href: "/settings/users",
    icon: icon(UsersRound as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.orange,
    access: SETTINGS_SECTION_ACCESS.admin,
  },
  {
    id: SETTING_SECTION.acquisition,
    title: "Acquisition",
    category: settingsCategories.library,
    description: "Indexers, download clients and profiles",
    keywords: "remote path mappings custom formats blocklists requests quality",
    href: "/settings/acquisition",
    icon: icon(Send as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.yellow,
    access: SETTINGS_SECTION_ACCESS.admin,
  },
  {
    id: SETTING_SECTION.connections,
    title: "Connections",
    category: settingsCategories.server,
    description: "Plugins, catalogs and external services",
    keywords: "download media managers",
    href: "/settings/connections",
    icon: icon(Plug as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.yellow,
    access: SETTINGS_SECTION_ACCESS.admin,
  },
  {
    id: SETTING_SECTION.playback,
    title: "Playback",
    category: settingsCategories.player,
    description: "Player defaults, streaming and HLS",
    keywords: "video transcoder",
    href: "/settings/playback",
    icon: icon(Film as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.green,
    access: SETTINGS_SECTION_ACCESS.admin,
  },
  {
    id: SETTING_SECTION.subtitles,
    title: "Subtitles",
    category: settingsCategories.player,
    description: "Languages, downloads and caption styles",
    keywords: "font scale opacity position",
    href: "/settings/subtitles",
    icon: icon(Captions as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.cyan,
    access: SETTINGS_SECTION_ACCESS.admin,
  },
  {
    id: SETTING_SECTION.generation,
    title: "Generation Pipeline",
    category: settingsCategories.library,
    description: "Scans, previews and background jobs",
    keywords: "collections taxonomy thumbnails trickplay fingerprints",
    href: "/settings/generation",
    icon: icon(ScanSearch as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.blue,
    access: SETTINGS_SECTION_ACCESS.admin,
  },
  {
    id: SETTING_SECTION.autoIdentify,
    title: "Metadata Identify",
    category: settingsCategories.library,
    description: "Providers and automatic matching",
    keywords: "identification plugins",
    href: "/settings/auto-identify",
    icon: icon(Sparkles as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.violet,
    access: SETTINGS_SECTION_ACCESS.admin,
  },
  {
    id: SETTING_SECTION.assistant,
    title: "Assistant",
    category: settingsCategories.server,
    description: "Enable AI, choose models and manage provider access",
    keywords: "AI LLM model OpenAI Anthropic Ollama local privacy chat",
    href: "/settings/assistant",
    icon: icon(Bot as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.cyan,
    access: SETTINGS_SECTION_ACCESS.admin,
  },
  {
    id: SETTING_SECTION.transcodeCache,
    title: "Transcode Cache",
    category: settingsCategories.player,
    description: "Video cache usage and storage limits",
    keywords: "prepared HLS size",
    href: "/settings/transcode-cache",
    icon: icon(HardDrive as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.magenta,
    access: SETTINGS_SECTION_ACCESS.admin,
  },
  {
    id: SETTING_SECTION.databaseBackups,
    title: "Database Backups",
    category: settingsCategories.server,
    description: "Snapshots, retention and restores",
    keywords: "recovery",
    href: "/settings/database-backups",
    icon: icon(Archive as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.red,
    access: SETTINGS_SECTION_ACCESS.admin,
  },
  {
    id: SETTING_SECTION.diagnostics,
    title: "Diagnostics",
    category: settingsCategories.server,
    description: "Server health and maintenance",
    keywords: "worker API database troubleshooting generated assets fingerprints",
    href: "/settings/diagnostics",
    icon: icon(Wrench as unknown as Component<Record<string, unknown>>),
    accent: PRISM_MATERIAL_SPECTRUM.orange,
    access: SETTINGS_SECTION_ACCESS.admin,
  },
];

export function settingsSectionById(id: string | null | undefined): SettingsSection | null {
  return settingsSections.find((section) => section.id === id) ?? null;
}

export function visibleSettingsSections(session: { canManageServer: boolean; isAdmin: boolean }): SettingsSection[] {
  if (!session.canManageServer) return [];
  return settingsSections.filter((section) => {
    if (section.access === SETTINGS_SECTION_ACCESS.admin) return session.isAdmin;
    return true;
  });
}

export const settingsDirectoryIcon = Settings2 as unknown as Component<Record<string, unknown>>;
export const settingsDirectoryAccent = PRISM_MATERIAL_SPECTRUM.red;
