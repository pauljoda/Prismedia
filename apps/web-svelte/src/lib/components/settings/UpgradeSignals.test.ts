import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { fetchSettings, updateSetting, type SettingDescriptor } from "$lib/api/settings";
import { settingKeys } from "$lib/settings/app-settings";
import { SETTING_SECTION } from "$lib/settings/settings-section-catalog";
import SettingsSectionPage from "./SettingsSectionPage.svelte";

vi.mock("$app/state", () => ({ page: { url: new URL("http://localhost:8008/settings/assistant") } }));
vi.mock("$lib/stores/session.svelte", () => ({
  useSession: () => ({ isAdmin: true, canManageServer: true, ai: { enabled: true, upgradeReady: true } }),
}));
vi.mock("$lib/api/settings", async importOriginal => ({
  ...await importOriginal<typeof import("$lib/api/settings")>(), fetchSettings: vi.fn(), updateSetting: vi.fn(),
}));
vi.mock("./AssistantSection.svelte", () => ({ default: () => {} }));

it("saves the selected upgrade signal independently of server AI and other signals", async () => {
  const key = settingKeys.upgradeSignalsDialogueBalance;
  const groupKey = key.split(".")[0];
  const dialogue: SettingDescriptor = { key, groupKey, label: "Dialogue balance", description: "Check speech levels",
    type: "boolean", value: true, defaultValue: true, isDefault: true, order: 10, options: [],
    constraints: null, inputKind: null, applyHint: null };
  const trials = { ...dialogue, key: settingKeys.upgradeSignalsDialogueTrials,
    label: "Try same-quality copies for quiet dialogue", value: false, defaultValue: false };
  const runtime = { ...dialogue, key: settingKeys.upgradeSignalsRuntime, label: "Episode runtime" };
  vi.mocked(fetchSettings).mockResolvedValue({
    groups: [{ key: groupKey, label: "AI Upgrade signals", description: "", order: 16, settings: [dialogue, trials, runtime] }],
  });
  vi.mocked(updateSetting).mockResolvedValue({ ...dialogue, value: false, isDefault: false });
  render(SettingsSectionPage, { sectionId: SETTING_SECTION.assistant });
  const control = await screen.findByRole("switch", { name: dialogue.label });
  const trial = screen.getByRole("switch", { name: trials.label });
  expect(trial).toHaveAttribute("aria-checked", "false");
  vi.mocked(updateSetting).mockResolvedValueOnce({ ...trials, value: true, isDefault: false });
  await fireEvent.click(trial);
  await waitFor(() => expect(trial).toHaveAttribute("aria-checked", "true"));
  expect(updateSetting).toHaveBeenCalledExactlyOnceWith(trials.key, true);
  vi.mocked(updateSetting).mockClear();
  await fireEvent.click(control);
  await waitFor(() => expect(control).toHaveAttribute("aria-checked", "false"));
  expect(updateSetting).toHaveBeenCalledExactlyOnceWith(key, false);
  expect(screen.getByRole("switch", { name: runtime.label })).toHaveAttribute("aria-checked", "true");
  expect(screen.getByRole("switch", { name: "Enable AI" })).toHaveAttribute("aria-checked", "true");
});
