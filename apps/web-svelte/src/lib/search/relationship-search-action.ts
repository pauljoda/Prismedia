import { Search } from "@lucide/svelte";
import type { EntityDetailActionButton } from "$lib/components/entities/entity-detail-types";
import { searchHref } from "./search-url";

/** Open all media linked to a person or tag, independently of the detail grid's loaded cards. */
export function relationshipSearchAction(id: string): EntityDetailActionButton {
  return {
    id: "relationship-search",
    label: "Open in Search",
    icon: Search,
    href: searchHref({ query: "", filters: { relationIds: id } }),
  };
}
