import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { changePassword, fetchOwnSessions, logout, revokeSession, saveDeviceCleanup } from "$lib/api/auth";
import { resetUserPassword } from "$lib/api/users";
import { loginDestination } from "$lib/components/auth/login-destination";
import Account from "./+page.svelte";

const session = vi.hoisted(() => ({
  user: { id: "reader", username: "reader", displayName: "Reader" },
  isAdmin: false, allowNsfw: false, canCreateLibraries: true, canRequestContent: false,
}));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => session }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/api/auth", () => ({
  fetchOwnSessions: vi.fn(), saveDeviceCleanup: vi.fn(), revokeSession: vi.fn(), logout: vi.fn(), updateProfile: vi.fn(), changePassword: vi.fn(),
}));
vi.mock("$lib/api/users", () => ({ resetUserPassword: vi.fn() }));

const device = {
  id: "tablet", deviceName: "Tablet", deviceId: null, applicationVersion: null, client: "Browser",
  createdAt: "2026-01-01", lastSeenAt: "2026-05-01", isCurrent: false,
};

describe("Account", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(fetchOwnSessions).mockResolvedValue({ items: [device], deviceCleanup: { enabled: false, days: 60 } });
  });
  afterEach(cleanup);

  it("stages the inactivity limit until confirmed and replaces the device list with the server result", async () => {
    vi.mocked(saveDeviceCleanup).mockResolvedValue({ items: [], deviceCleanup: { enabled: true, days: 30 } });
    render(Account);
    await fireEvent.click(await screen.findByRole("switch", { name: "Auto clear stale devices" }));
    const input = screen.getByRole("spinbutton", { name: "Inactivity limit in days" });
    expect((input as HTMLInputElement).value).toBe("60");
    await fireEvent.input(input, { target: { value: "30" } });
    await fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    expect(saveDeviceCleanup).not.toHaveBeenCalled();
    await fireEvent.click(await screen.findByRole("button", { name: "Apply limit" }));
    expect(await screen.findByText("Device settings saved.")).toBeTruthy();
    expect(saveDeviceCleanup).toHaveBeenCalledExactlyOnceWith({ enabled: true, days: 30 });
    expect(screen.queryByText("Tablet")).toBeNull();
  });

  it("keeps return routes local even after browser URL normalization", () => {
    const destination = (value: string) => loginDestination(new URL("http://localhost/login?returnTo=" + encodeURIComponent(value)));
    expect(destination("/books?q=read")).toBe("/books?q=read");
    for (const path of ["//example.com", "/\\example.com", "/..//example.com", "/\t/example.com"]) {
      expect(destination(path)).toBe("/");
    }
  });

  it("shows restricted members only their access and confirms revocation after retrying a failed load", async () => {
    vi.mocked(fetchOwnSessions).mockRejectedValueOnce(new Error("Offline"));
    render(Account);
    expect(screen.queryByRole("link", { name: "Manage users" })).toBeNull();
    expect(screen.queryByRole("switch")).toBeNull();
    await fireEvent.click(await screen.findByRole("button", { name: "Retry" }));
    await fireEvent.click(await screen.findByRole("button", { name: "Sign out Tablet" }));
    expect(revokeSession).not.toHaveBeenCalled();
    await fireEvent.click(await screen.findByRole("button", { name: "Sign out" }));
    await waitFor(() => expect(revokeSession).toHaveBeenCalledExactlyOnceWith("tablet"));
    expect(await screen.findByText("Tablet signed out.")).toBeVisible();
  });

  it("does not proceed to another account when signing out fails", async () => {
    vi.mocked(logout).mockRejectedValueOnce(new Error("Unavailable"));
    render(Account);
    await fireEvent.click(screen.getByRole("button", { name: "Switch account" }));
    expect(logout).not.toHaveBeenCalled();
    await fireEvent.click(await screen.findByRole("button", { name: "Sign out and switch" }));
    expect(await screen.findByText("Unavailable")).toBeVisible();
    expect(logout).toHaveBeenCalledTimes(1);
  });

  it("uses self-service password verification and reloads devices after success", async () => {
    render(Account);
    await fireEvent.click(screen.getByRole("button", { name: "Change password" }));
    const dialog = within(await screen.findByRole("dialog"));
    const submit = dialog.getByRole("button", { name: "Change password" });
    await fireEvent.input(dialog.getByLabelText("New password"), { target: { value: "other-demo" } });
    await fireEvent.input(dialog.getByLabelText("Confirm new password"), { target: { value: "other-demo" } });
    expect(submit).toBeDisabled();
    await fireEvent.input(dialog.getByLabelText("Current password"), { target: { value: "first-demo" } });
    await fireEvent.click(submit);
    await waitFor(() => expect(fetchOwnSessions).toHaveBeenCalledTimes(2));
    expect(changePassword).toHaveBeenCalledExactlyOnceWith({ currentPassword: "first-demo", newPassword: "other-demo" });
    expect(resetUserPassword).not.toHaveBeenCalled();
  });
});
