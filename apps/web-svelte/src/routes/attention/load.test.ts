import { describe, expect, it } from "vitest";
import { USER_ROLE } from "$lib/api/generated/codes";
import { load } from "./+page";

function visit(role: string) {
  return load({ parent: async () => ({ user: { role, canCreateLibraries: true } }) } as never);
}

describe("Needs attention access", () => {
  it("allows an administrator to follow a deep link", async () => {
    await expect(visit(USER_ROLE.admin)).resolves.toEqual({});
  });

  it("redirects a member with library management permissions before the page mounts", async () => {
    await expect(visit(USER_ROLE.member)).rejects.toMatchObject({ status: 307, location: "/" });
  });
});
