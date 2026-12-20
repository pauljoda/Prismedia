import { describe, expect, it } from "vitest";
import { USER_ROLE } from "$lib/api/generated/codes";
import { SessionStore } from "$lib/stores/session.svelte";
import { navItemVisible } from "./nav-visibility";

function member(canRequestContent: boolean): SessionStore {
  return new SessionStore({
    needsSetup: false,
    user: {
      id: "member-id",
      username: "member",
      displayName: "Member",
      role: USER_ROLE.member,
      allowNsfw: false,
      canCreateLibraries: false,
      canRequestContent,
      enabled: true,
      lastLoginAt: null,
      createdAt: "2026-08-28T00:00:00Z",
      updatedAt: "2026-08-28T00:00:00Z",
    },
  });
}

describe("navItemVisible", () => {
  it("hides Assistant until the server enables it and removes it again when disabled", () => {
    const session = member(true);
    expect(navItemVisible("/assistant", session)).toBe(false);
    session.ai = { enabled: true, upgradeReady: false };
    expect(navItemVisible("/assistant", session)).toBe(true);
    session.disableAi();
    expect(navItemVisible("/assistant", session)).toBe(false);
  });

  it("keeps Needs attention exclusive to administrators", () => {
    const session = member(true);
    session.user!.canCreateLibraries = true;
    expect(navItemVisible("/attention", session)).toBe(false);
    session.user!.role = USER_ROLE.admin;
    expect(navItemVisible("/attention", session)).toBe(true);
  });

  it("shows Request only to members with the request permission", () => {
    expect(navItemVisible("/request", member(true))).toBe(true);
    expect(navItemVisible("/request", member(false))).toBe(false);
  });
});
