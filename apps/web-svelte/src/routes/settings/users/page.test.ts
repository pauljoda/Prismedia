import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { USER_ROLE } from "$lib/api/generated/codes";
import type { LibraryRoot, UserResponse } from "$lib/api/generated/model";
import { fetchLibraryRoots } from "$lib/api/settings";
import { createUser, fetchUsers, replaceLibraryAccessForUser, updateUser } from "$lib/api/users";
import Page from "./+page.svelte";

const session = vi.hoisted(() => ({ user: { id: "self" }, isAdmin: true }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => session }));
vi.mock("$lib/api/settings", () => ({ fetchLibraryRoots: vi.fn() }));
vi.mock("$lib/api/users", () => ({
  fetchUsers: vi.fn(), createUser: vi.fn(), updateUser: vi.fn(), deleteUser: vi.fn(),
  resetUserPassword: vi.fn(), replaceLibraryAccessForUser: vi.fn(),
}));

const member: UserResponse = {
  id: "reader", username: "reader", displayName: "Local Reader", role: USER_ROLE.member,
  allowNsfw: true, enabled: true, canRequestContent: true, canCreateLibraries: false,
  lastLoginAt: null, createdAt: "", updatedAt: "", libraryRootIds: ["Books", "Restricted"],
};
const roots: LibraryRoot[] = ["Books", "Cinema", "Music", "Shows", "Albums", "Restricted"].map(label => ({
  id: label, label, path: "/" + label, enabled: true, recursive: true,
  scanVideos: true, scanImages: false, scanAudio: false, scanBooks: false,
  isNsfw: label === "Restricted", lastScannedAt: null, createdAt: "", updatedAt: "",
}));

describe("User permissions", () => {
  beforeEach(() => {
    session.isAdmin = true;
    vi.clearAllMocks();
    vi.mocked(fetchUsers).mockResolvedValue([member, { ...member, id: "self", username: "owner", role: USER_ROLE.admin }]);
    vi.mocked(fetchLibraryRoots).mockResolvedValue(roots);
    vi.mocked(updateUser).mockResolvedValue({ ...member, libraryRootIds: null });
    vi.mocked(replaceLibraryAccessForUser).mockResolvedValue(undefined);
  });
  afterEach(cleanup);

  it("does not fetch accounts or roots for non-administrators", () => {
    session.isAdmin = false;
    render(Page);
    expect(fetchUsers).not.toHaveBeenCalled();
    expect(fetchLibraryRoots).not.toHaveBeenCalled();
    expect(screen.queryByRole("button", { name: "Add user" })).toBeNull();
  });

  it("keeps the signed-in administrator's role and enabled status locked", async () => {
    render(Page);
    await fireEvent.click(await screen.findByRole("button", { name: "Edit owner" }));
    expect(await screen.findByLabelText("Role")).toBeDisabled();
    expect(screen.queryByRole("switch", { name: "Account enabled" })).toBeNull();
    expect(screen.queryByRole("checkbox")).toBeNull();
  });

  it("distinguishes administrator access from explicit library grants during a search", async () => {
    render(Page);
    const search = await screen.findByRole("searchbox", { name: "Search users" });
    await fireEvent.input(search, { target: { value: "books" } });
    expect(screen.getByText("Books · Library grant")).toBeVisible();
    expect(screen.getByText("Books · Administrator access")).toBeVisible();
    await fireEvent.input(search, { target: { value: "cinema" } });
    expect(screen.queryByRole("article", { name: "reader" })).toBeNull();
    expect(screen.getByText("Cinema · Administrator access")).toBeVisible();
  });

  it("writes only the changed name, leaving current grants and permissions alone", async () => {
    render(Page);
    await fireEvent.click(await screen.findByRole("button", { name: "Edit reader" }));
    await fireEvent.input(await screen.findByLabelText("Display name"), { target: { value: "New reader" } });
    await fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    await waitFor(() => expect(updateUser).toHaveBeenCalledExactlyOnceWith("reader", { displayName: "New reader" }));
    expect(replaceLibraryAccessForUser).not.toHaveBeenCalled();
  });

  it("keeps an unavailable grant list unknown before and after saving profile details", async () => {
    vi.mocked(fetchUsers).mockResolvedValue([{ ...member, libraryRootIds: null }]);
    render(Page);
    await fireEvent.click(await screen.findByRole("button", { name: "Edit reader" }));
    expect(await screen.findByText(/Library access is unavailable/)).toBeVisible();
    expect(screen.queryByRole("checkbox")).toBeNull();
    await fireEvent.input(screen.getByLabelText("Display name"), { target: { value: "New reader" } });
    await fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(screen.getByText(/Library access unavailable/)).toBeVisible();
    expect(replaceLibraryAccessForUser).not.toHaveBeenCalled();
  });

  it("allows adding the first grant when an empty snapshot was actually provided", async () => {
    vi.mocked(fetchUsers).mockResolvedValue([{ ...member, libraryRootIds: [] }]);
    render(Page);
    await fireEvent.click(await screen.findByRole("button", { name: "Edit reader" }));
    await fireEvent.click(await screen.findByRole("checkbox", { name: "Books" }));
    await fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    await waitFor(() => expect(replaceLibraryAccessForUser).toHaveBeenCalledExactlyOnceWith("reader", ["Books"]));
    expect(updateUser).not.toHaveBeenCalled();
  });

  it("retains off-screen selections when searching and removes restricted grants when blocking NSFW", async () => {
    render(Page);
    vi.mocked(updateUser).mockResolvedValue({ ...member, allowNsfw: false });
    await fireEvent.click(await screen.findByRole("button", { name: "Edit reader" }));
    await fireEvent.input(await screen.findByRole("searchbox", { name: "Search libraries" }), { target: { value: "cinema" } });
    await fireEvent.click(screen.getByRole("checkbox", { name: "Cinema" }));
    await fireEvent.click(screen.getByRole("switch", { name: "Allow NSFW content" }));
    await fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    await waitFor(() => expect(replaceLibraryAccessForUser).toHaveBeenCalledExactlyOnceWith("reader", ["Books", "Cinema"]));
    expect(updateUser).toHaveBeenCalledExactlyOnceWith("reader", { allowNsfw: false });
  });

  it("retries only the failed library assignment after creating an account", async () => {
    vi.mocked(createUser).mockResolvedValue({ ...member, username: "new", id: "new", libraryRootIds: null });
    vi.mocked(replaceLibraryAccessForUser).mockRejectedValueOnce(new Error("Unavailable"));
    render(Page);
    await screen.findByRole("button", { name: "Edit reader" });
    await fireEvent.click(screen.getByRole("button", { name: "Add user" }));
    await fireEvent.input(await screen.findByLabelText(/^Username/), { target: { value: "new" } });
    await fireEvent.input(screen.getByLabelText(/^Password/), { target: { value: "sample-only" } });
    await fireEvent.click(screen.getByRole("checkbox", { name: "Books" }));
    await fireEvent.click(screen.getByRole("button", { name: "Create user" }));
    await fireEvent.click(await screen.findByRole("button", { name: "Retry access" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(createUser).toHaveBeenCalledTimes(1);
    expect(updateUser).not.toHaveBeenCalled();
    expect(replaceLibraryAccessForUser).toHaveBeenCalledTimes(2);
    expect(replaceLibraryAccessForUser).toHaveBeenLastCalledWith("new", ["Books"]);
  });
});
