import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { page } from "$app/state";
import { fetchLibraryConfig, fetchSettings, updateSetting, type SettingsCatalogResponse, type SettingDescriptor } from "$lib/api/settings";
import { settingKeys } from "$lib/settings/app-settings";
import { SETTING_SECTION } from "$lib/settings/settings-section-catalog";
import SettingsSectionPage from "$lib/components/settings/SettingsSectionPage.svelte";
import Directory from "./+page.svelte";

const session = vi.hoisted(() => ({ canManageServer: true, isAdmin: true }));
const health = vi.hoisted(() => vi.fn());
vi.mock("$lib/components/settings/ServerHealth.svelte", () => ({ default: health }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => session }));
vi.mock("$app/navigation", async importOriginal => ({
  ...await importOriginal<typeof import("$app/navigation")>(),
  goto: vi.fn(),
}));
vi.mock("$lib/api/settings", async importOriginal => ({
  ...await importOriginal<typeof import("$lib/api/settings")>(),
  fetchSettings: vi.fn(),
  fetchLibraryConfig: vi.fn(),
  updateSetting: vi.fn(),
}));

const original = page.url;
const groupKey = settingKeys.hlsFfmpegPath.split(".")[0];
const pathSetting: SettingDescriptor = {
  key: settingKeys.hlsFfmpegPath, groupKey, label: "ffmpeg path", description: "Encoder executable",
  type: "string", value: "private-example", defaultValue: "private-example", isDefault: true, order: 0,
  constraints: null, options: [], inputKind: null, applyHint: null,
};
const catalog: SettingsCatalogResponse = {
  groups: [{
    key: groupKey, label: "HLS Transcoding", description: "", order: 1,
    settings: [
      pathSetting,
      { ...pathSetting, key: settingKeys.hlsTranscoderProfile, label: "HLS transcoder", type: "select",
        options: [{ label: "Café custom", value: "custom" }] },
    ],
  }],
};

function visit(path: string) {
  page.url = new URL(path, "http://localhost") as typeof page.url;
}

describe("Settings directory", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    session.canManageServer = session.isAdmin = true;
    vi.mocked(fetchSettings).mockResolvedValue(catalog);
    vi.mocked(fetchLibraryConfig).mockResolvedValue({ settings: catalog, roots: [] });
    visit("/settings");
  });

  afterEach(() => {
    cleanup();
    page.url = original;
  });

  it("restores the query, links to matching names and options, and keeps stored values out of search", async () => {
    visit("/settings?q=ffmpeg");
    render(Directory);
    const link = await screen.findByRole("link", { name: "ffmpeg path" });
    expect(link).toHaveAttribute("href", "/settings/playback?setting=" + settingKeys.hlsFfmpegPath + "&from=%2Fsettings%3Fq%3Dffmpeg");
    expect(health).not.toHaveBeenCalled();
    const input = screen.getByRole("searchbox");
    await fireEvent.input(input, { target: { value: "playback cafe" } });
    expect(screen.getByRole("link", { name: "HLS transcoder" })).toBeVisible();
    await fireEvent.input(input, { target: { value: "private-example" } });
    expect(screen.getByText("No matching settings")).toBeVisible();
    await fireEvent.input(input, { target: { value: "" } });
    expect(health).toHaveBeenCalled();
    expect(fetchSettings).toHaveBeenCalledTimes(1);
  });

  it("requests neither the catalog nor server health for a library manager", () => {
    session.isAdmin = false;
    render(Directory);
    expect(screen.getByRole("link", { name: /Watched Libraries/ })).toBeVisible();
    expect(screen.getAllByRole("link")).toHaveLength(1);
    expect(health).not.toHaveBeenCalled();
    expect(fetchSettings).not.toHaveBeenCalled();
  });

  it("keeps Diagnostics available when the catalog fails and retries the search", async () => {
    vi.mocked(fetchSettings).mockRejectedValueOnce(new Error("Unavailable"));
    render(Directory);
    const retry = await screen.findByRole("button", { name: "Retry" });
    expect(screen.getByRole("link", { name: /Diagnostics/ })).toBeVisible();
    await fireEvent.click(retry);
    await fireEvent.input(screen.getByRole("searchbox"), { target: { value: "ffmpeg" } });
    expect(await screen.findByRole("link", { name: "ffmpeg path" })).toBeVisible();
  });

  it("focuses the matched setting and preserves uncommitted text across in-section filters", async () => {
    visit("/settings/playback?setting=" + settingKeys.hlsFfmpegPath + "&from=%2Fsettings%3Fq%3Dffmpeg");
    render(SettingsSectionPage, { sectionId: SETTING_SECTION.playback });
    const field = await screen.findByLabelText("ffmpeg path");
    await waitFor(() => expect(field.closest("[data-setting-target]")).toHaveFocus());
    expect(screen.getByRole("link", { name: "Settings" })).toHaveAttribute("href", "/settings?q=ffmpeg");
    await fireEvent.input(field, { target: { value: "new path" } });
    const filter = screen.getByRole("searchbox");
    await fireEvent.input(filter, { target: { value: "transcoder" } });
    expect(field).not.toBeVisible();
    await fireEvent.input(filter, { target: { value: "" } });
    expect(field).toBeVisible();
    expect(field).toHaveValue("new path");
    expect(updateSetting).not.toHaveBeenCalled();
  });
});
