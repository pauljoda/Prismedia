import type { PhotoFilters } from "$lib/api/photos";
import {
  COLLECTION_RULE_FIELD as FIELD,
  COLLECTION_RULE_GROUP_OPERATOR as GROUP,
  COLLECTION_RULE_OPERATOR as OP,
  type CollectionRuleFieldCode,
} from "$lib/api/generated/codes";
import {
  COLLECTION_RULE_FIELDS,
  type CollectionConditionValue,
  type CollectionOperator,
  type CollectionRuleCondition,
  type CollectionRuleGroup,
  type CollectionRuleNode,
} from "$lib/collections/models";
import type { CollectionRuleScope } from "$lib/collections/rule-editor";
import { ENTITY_KIND } from "$lib/entities/entity-codes";

/** Fields that are useful for photos, the most used first. */
const PHOTO_FIELDS: CollectionRuleFieldCode[] = [
  FIELD.tags,
  FIELD.takenAt,
  FIELD.favorite,
  FIELD.rating,
  FIELD.performers,
  FIELD.camera,
  FIELD.title,
  FIELD.libraryRootId,
  FIELD.organized,
  FIELD.createdAt,
  FIELD.isNsfw,
  FIELD.width,
  FIELD.height,
  FIELD.fileSize,
  FIELD.format,
];

/** Limits a rule editor to photos, so that a smart album never picks up other media. */
export const PHOTO_RULES: CollectionRuleScope = {
  kind: ENTITY_KIND.image,
  fields: PHOTO_FIELDS.flatMap((code) => COLLECTION_RULE_FIELDS.filter((field) => field.field === code)),
};

/** Whether rules only ever match photos, and only use fields offered for photos. */
export function areForPhotos(rules: CollectionRuleGroup): boolean {
  return rules.children.every((child) =>
    child.type === "group"
      ? areForPhotos(child)
      : child.entityTypes.length === 1 &&
        child.entityTypes[0] === PHOTO_RULES.kind &&
        PHOTO_RULES.fields.some((field) => field.field === child.field));
}

/** Rules that match the photos shown for a choice of tags and filters. */
export function rulesForPhotos(filters: PhotoFilters, tagNames: string[]): CollectionRuleGroup {
  const children = tagNames.map((name) => condition(FIELD.tags, OP.in, [name]));
  if (filters.query) children.push(condition(FIELD.title, OP.contains, filters.query));
  if (filters.libraryRootId) children.push(condition(FIELD.libraryRootId, OP.equals, filters.libraryRootId));
  if (filters.favorite) children.push(condition(FIELD.favorite, OP.isTrue));
  if (filters.unrated) children.push(condition(FIELD.rating, OP.isNull));
  if (filters.ratingMin !== undefined) children.push(condition(FIELD.rating, OP.greaterEqual, Number(filters.ratingMin)));
  if (filters.ratingMax !== undefined) children.push(condition(FIELD.rating, OP.lessEqual, Number(filters.ratingMax)));
  if (filters.organized !== undefined) children.push(condition(FIELD.organized, filters.organized ? OP.isTrue : OP.isFalse));
  if (filters.nsfw !== undefined) children.push(condition(FIELD.isNsfw, filters.nsfw ? OP.isTrue : OP.isFalse));
  return { type: "group", operator: GROUP.and, children };
}

/** Puts rules into a few words each, for labels. Rules that cannot be read are left out. */
export function describeRules(json: string | null, libraries: readonly { id: string; label: string }[] = []): string[] {
  if (!json) return [];
  let rules: CollectionRuleGroup;
  try {
    rules = JSON.parse(json) as CollectionRuleGroup;
  } catch {
    return [];
  }
  if (!Array.isArray(rules?.children) || rules.children.length === 0) return [];
  return rules.operator === GROUP.and ? rules.children.map(describe) : [describe(rules)];

  function describe(node: CollectionRuleNode): string {
    if (node.type === "condition") return describeCondition(node, libraries);
    const parts = node.children.map(describe);
    if (node.operator === GROUP.not) return `Not ${parts.join(" and ")}`;
    return parts.join(node.operator === GROUP.or ? " or " : " and ");
  }
}

function describeCondition(
  { field: code, operator, value }: CollectionRuleCondition,
  libraries: readonly { id: string; label: string }[],
): string {
  const label = COLLECTION_RULE_FIELDS.find((field) => field.field === code)?.label ?? code;
  const values = (Array.isArray(value) ? value : [value]).map(String);
  const shown = code === FIELD.libraryRootId
    ? values.map((id) => libraries.find((library) => library.id === id)?.label ?? label)
    : values;
  // Names say what they are; numbers and dates need their field.
  const names = code === FIELD.tags || code === FIELD.performers || code === FIELD.libraryRootId;
  const text: Record<CollectionOperator, string> = {
    [OP.equals]: names ? shown.join(" or ") : `${label} ${shown[0]}`,
    [OP.notEquals]: names ? `Not ${shown.join(" or ")}` : `${label} not ${shown[0]}`,
    [OP.contains]: `${label} “${shown[0]}”`,
    [OP.notContains]: `${label} without “${shown[0]}”`,
    [OP.greaterThan]: `${label} > ${shown[0]}`,
    [OP.lessThan]: `${label} < ${shown[0]}`,
    [OP.greaterEqual]: `${label} ≥ ${shown[0]}`,
    [OP.lessEqual]: `${label} ≤ ${shown[0]}`,
    [OP.between]: `${label} ${wholeYear(shown) ?? shown.join(" – ")}`,
    [OP.in]: names ? shown.join(" or ") : `${label} ${shown.join(" or ")}`,
    [OP.notIn]: names ? `Not ${shown.join(" or ")}` : `${label} not ${shown.join(" or ")}`,
    [OP.isNull]: `No ${label.toLowerCase()}`,
    [OP.isNotNull]: `Has ${label.toLowerCase()}`,
    [OP.isTrue]: label,
    [OP.isFalse]: `Not ${label}`,
  };
  return text[operator] ?? label;
}

/** The year that a range of dates covers exactly. */
function wholeYear([from, to]: string[]): string | undefined {
  const year = from.slice(0, 4);
  return from === `${year}-01-01` && to === `${year}-12-31` ? year : undefined;
}

function condition(
  field: CollectionRuleFieldCode,
  operator: CollectionOperator,
  value: CollectionConditionValue = null,
): CollectionRuleCondition {
  return { type: "condition", entityTypes: [PHOTO_RULES.kind], field, operator, value };
}
