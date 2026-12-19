import { dev } from "$app/env";
import { error } from "@sveltejs/kit";

/** The assistant component gallery exists only in development builds. */
export function load() {
  if (!dev) error(404, "Not found");
}
