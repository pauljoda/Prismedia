import {
  getVisualFilters as read, putVisualFilters as write, deleteVisualFilters as remove, listVisualFilterSources,
} from "$lib/api/generated/prismedia";
import type {
  VisualFilterAdjustments as WireAdjustments, VisualFilterProfile as WireProfile, VisualFilterState as WireState,
  VisualFilterSourcePage, VisualFilterSource,
} from "$lib/api/generated/model";
import { unwrapGenerated } from "$lib/api/generated-response";

export type { VisualFilterSource, VisualFilterSourcePage };
export type VisualFilterAdjustments = { [K in keyof WireAdjustments]-?: number };
export type VisualFilterProfile = Omit<WireProfile, "adjustments"> & { adjustments: VisualFilterAdjustments };
export type VisualFilterState = Omit<WireState, "own" | "inherited" | "effective"> & {
  own: VisualFilterProfile | null;
  inherited: VisualFilterProfile | null;
  effective: VisualFilterProfile | null;
};

/** A saved neutral profile intentionally suppresses any darker or brighter ancestor setting. */
export function neutralAdjustments(): VisualFilterAdjustments {
  return { shadows: 0, brightness: 0, contrast: 0, saturation: 0, warmth: 0, hue: 0 };
}

function profile(value?: WireProfile | null): VisualFilterProfile | null {
  if (!value) return null;
  const { shadows, brightness, contrast, saturation, warmth, hue } = value.adjustments;
  return { ...value, adjustments: {
    shadows: Number(shadows), brightness: Number(brightness), contrast: Number(contrast),
    saturation: Number(saturation), warmth: Number(warmth), hue: Number(hue),
  } };
}

function fromWire(state: WireState): VisualFilterState {
  return { ...state, own: profile(state.own), effective: profile(state.effective), inherited: profile(state.inherited) };
}

export async function getVisualFilters(entityId: string, signal?: AbortSignal, hideNsfw?: boolean) {
  return fromWire(unwrapGenerated<WireState>(
    await read(entityId, { hideNsfw }, { signal }), "Couldn’t load picture settings.",
  ));
}

export async function putVisualFilters(entityId: string, values: VisualFilterAdjustments, hideNsfw?: boolean) {
  return fromWire(unwrapGenerated<WireState>(
    await write(entityId, values, { hideNsfw }), "Couldn’t save picture settings.",
  ));
}

export async function deleteVisualFilters(entityId: string, hideNsfw?: boolean) {
  return fromWire(unwrapGenerated<WireState>(
    await remove(entityId, { hideNsfw }), "Couldn’t remove picture settings.",
  ));
}

export async function previewSources(
  entityId: string, search: string, offset: number, hideNsfw: boolean, signal: AbortSignal,
) {
  return unwrapGenerated<VisualFilterSourcePage>(
    await listVisualFilterSources(entityId, { search, offset, limit: 30, hideNsfw }, { signal }),
    "Couldn’t load preview sources.",
  );
}
