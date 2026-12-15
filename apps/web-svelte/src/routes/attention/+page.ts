import { redirect } from "@sveltejs/kit";
import { USER_ROLE } from "$lib/api/generated/codes";
import type { PageLoad } from "./$types";

/** Resolve the root authentication guard before mounting this administrator-only workspace. */
export const load: PageLoad = async ({ parent }) => {
  const { user } = await parent();
  if (user?.role !== USER_ROLE.admin) redirect(307, "/");
  return {};
};
