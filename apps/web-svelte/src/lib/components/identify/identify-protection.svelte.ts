import { getEntityMetadataFields } from "$lib/api/generated/prismedia";
import type { MetadataFieldResponse } from "$lib/api/generated/model";
import { unwrapGenerated } from "$lib/api/generated-response";

/** Fetch protection only for the current review. New entities have no stored locks. */
export function reviewProtection(getEntityId: () => string | null | undefined) {
  let locked = $state.raw<ReadonlySet<string>>(new Set());
  let unavailable = $state(false);
  $effect(() => {
    const id = getEntityId();
    locked = new Set();
    unavailable = false;
    if (!id) return;
    const controller = new AbortController();
    void load(id, controller.signal);
    return () => controller.abort();
  });

  async function load(id: string, signal: AbortSignal) {
    try {
      const response = await getEntityMetadataFields(id, { signal });
      if (signal.aborted) return;
      const fields = unwrapGenerated<MetadataFieldResponse[]>(response, "Could not load metadata protection");
      locked = new Set(fields.filter(field => field.isLocked).map(field => field.field));
    } catch {
      if (!signal.aborted) unavailable = true;
    }
  }

  return {
    get locked() { return locked; },
    get unavailable() { return unavailable; },
  };
}
