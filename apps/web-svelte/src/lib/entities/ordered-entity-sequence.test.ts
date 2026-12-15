import { beforeEach, describe, expect, it, vi } from "vitest";
import type { EntityThumbnail } from "$lib/api/generated/model";
import type { EntityCardFull } from "$lib/api/entities";
import {
  CAPABILITY_KIND,
  ENTITY_KIND,
} from "$lib/entities/entity-codes";
import { ENTITY_SEQUENCE_ROLE } from "$lib/api/generated/codes";

const mocks = vi.hoisted(() => ({
  fetchEntity: vi.fn(),
  fetchEntityChildren: vi.fn(),
}));

vi.mock("$lib/api/entities", () => ({
  completeEntityChildren: async (entity: unknown) => entity,
  fetchEntity: mocks.fetchEntity,
  fetchEntityChildren: mocks.fetchEntityChildren,
}));

import { resolveOrderedEntitySequence } from "./ordered-entity-sequence";

describe("ordered Entity sequences", () => {
  beforeEach(() => {
    mocks.fetchEntity.mockReset();
    mocks.fetchEntityChildren.mockReset();
  });

  it("keeps direct items in their own root scope", async () => {
    const root = detail("series", ENTITY_KIND.comicSeries, null, 0, {
      [ENTITY_KIND.comicInstallment]: ["direct-2", "direct-1"],
      [ENTITY_KIND.comicVolume]: ["volume-1"],
    });
    const selected = sequenceItem("direct-1", "series", 1);
    root.childrenByKind[0].entities = [
      thumbnail("direct-2", "Direct 2", 2, "series"),
      thumbnail("direct-1", "Direct 1", 1, "series"),
    ];
    mocks.fetchEntity.mockResolvedValue(root);

    const result = await resolveOrderedEntitySequence(selected);

    expect(result?.items.map((item) => item.id)).toEqual(["direct-1", "direct-2"]);
    expect(mocks.fetchEntity).toHaveBeenCalledTimes(1);
    expect(mocks.fetchEntityChildren).not.toHaveBeenCalled();
  });

  it("orders grouped items by container before their local item order", async () => {
    const root = detail("series", ENTITY_KIND.comicSeries, null, 0, {
      [ENTITY_KIND.comicInstallment]: ["direct-1"],
      [ENTITY_KIND.comicVolume]: ["volume-2", "volume-1"],
    });
    root.childrenByKind[1].entities = [
      { ...thumbnail("volume-2", "Volume 2", 2, "series"), kind: ENTITY_KIND.comicVolume },
      { ...thumbnail("volume-1", "Volume 1", 1, "series"), kind: ENTITY_KIND.comicVolume },
    ];
    const selected = sequenceItem("chapter-1", "volume-1", 0);
    const first = detail("volume-1", ENTITY_KIND.comicVolume, "series", 1, {});
    mocks.fetchEntity.mockResolvedValueOnce(first).mockResolvedValueOnce(root);
    mocks.fetchEntityChildren.mockResolvedValue([
      { parentId: "volume-1", items: [
        thumbnail("chapter-2", "Chapter 2", 1, "volume-1"),
        thumbnail("chapter-1", "Chapter 1", 0, "volume-1"),
      ] },
      { parentId: "volume-2", items: [thumbnail("chapter-3", "Chapter 3", 0, "volume-2")] },
    ]);

    const result = await resolveOrderedEntitySequence(selected);

    expect(mocks.fetchEntityChildren).toHaveBeenCalledWith(["volume-1", "volume-2"], undefined);
    expect(mocks.fetchEntity).toHaveBeenCalledTimes(2);
    expect(result?.items.map((item) => item.id)).toEqual([
      "chapter-1",
      "chapter-2",
      "chapter-3",
    ]);
    expect(result?.items.some((item) => item.id === "direct-1")).toBe(false);
  });
});

function sequenceItem(
  id: string,
  parentEntityId: string,
  sortOrder: number,
): EntityCardFull {
  return {
    ...detail(id, ENTITY_KIND.comicInstallment, parentEntityId, sortOrder, {}),
    capabilities: [{
      kind: CAPABILITY_KIND.orderedSequence,
      role: ENTITY_SEQUENCE_ROLE.item,
      itemKind: ENTITY_KIND.comicInstallment,
      containerKinds: [ENTITY_KIND.comicSeries, ENTITY_KIND.comicVolume],
    }],
  } as unknown as EntityCardFull;
}

function detail(
  id: string,
  kind: EntityCardFull["kind"],
  parentEntityId: string | null,
  sortOrder: number,
  children: Record<string, string[]>,
): EntityCardFull {
  return {
    id,
    kind,
    title: id,
    parentEntityId,
    sortOrder,
    capabilities: [],
    childrenByKind: Object.entries(children).map(([childKind, ids]) => ({
      kind: childKind,
      label: childKind,
      entities: ids.map((childId) => ({ id: childId })),
    })),
    relationships: [],
  } as unknown as EntityCardFull;
}

function thumbnail(
  id: string,
  title: string,
  sortOrder: number,
  parentEntityId: string,
): EntityThumbnail {
  return {
    id,
    kind: ENTITY_KIND.comicInstallment,
    title,
    parentEntityId,
    sortOrder,
  } as EntityThumbnail;
}
