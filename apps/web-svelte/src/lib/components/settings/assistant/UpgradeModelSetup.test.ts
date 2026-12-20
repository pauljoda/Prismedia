import { fireEvent, render, screen } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ASSISTANT_MODEL_ROLE, ASSISTANT_EGRESS_CATEGORY, ASSISTANT_PROVIDER_KIND } from "$lib/api/generated/codes";
import UpgradeModelSetup from "./UpgradeModelSetup.svelte";

const chat = { role: ASSISTANT_MODEL_ROLE.chat, model: "example", providerId: "connected", requiredCapabilities: [],
  fallbackRole: null, reasoningEffort: null, maxOutputTokens: null };
const provider = { id: "connected", name: "Library provider", enabled: true, kind: ASSISTANT_PROVIDER_KIND.openRouter,
  hasApiKey: true, endpoint: null, updatedAt: "", egressCategories: [ASSISTANT_EGRESS_CATEGORY.metadata] };
const background = { ...chat, role: ASSISTANT_MODEL_ROLE.background, model: null, providerId: null };

it("copies the saved Chat model only on explicit choice and links back to the series", async () => {
  const seriesId = "b2345678-1234-1234-1234-123456789000";
  const onSave = vi.fn(async () => null);
  const props = { seriesId, providers: [provider], assignments: [chat, background], onSave };
  const { rerender } = render(UpgradeModelSetup, { props });
  expect(onSave).not.toHaveBeenCalled();
  expect(screen.getByText(/Provider charges/)).toBeVisible();
  await fireEvent.click(screen.getByRole("button", { name: "Use Chat model" }));
  expect(onSave).toHaveBeenCalledWith(ASSISTANT_MODEL_ROLE.background, chat.providerId, chat.model, null, null);
  await rerender({ ...props, assignments: [chat, { ...chat, role: background.role }] });
  expect(screen.queryByRole("button")).toBeNull();
  expect(screen.getByRole("link")).toHaveAttribute("href", "/series/" + seriesId + "?tab=ai-upgrade");
});

it("explains missing permission without granting it or changing models", () => {
  render(UpgradeModelSetup, { props: { seriesId: null, assignments: [chat, background],
    providers: [{ ...provider, egressCategories: [] }], onSave: vi.fn() } });
  expect(screen.getByText(/Titles and descriptions/)).toBeVisible();
  expect(screen.queryByRole("button")).toBeNull();
});
