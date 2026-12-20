<!--
  One inline settings row for hand-built settings: label and a short description on the left,
  its control on the right, and optional detail underneath. Matches SettingsControl so custom
  sections read like the catalog-driven ones. Place rows in a `divide-y` panel.
-->
<script lang="ts">
  import type { Snippet } from "svelte";
  import { Field, cn } from "@prismedia/ui-svelte";

  interface Props {
    /** Row label. */
    label: string;
    /** Id of the control the label names; without it the label is plain text. */
    for?: string;
    /** Id for the description, so the control can reference it with aria-describedby. */
    descriptionId?: string;
    /** Short description, or richer description markup. */
    description?: string | Snippet;
    /** Leading identity mark, such as a connection's logo. */
    media?: Snippet;
    /** Optional label adornment, such as a status badge. */
    badge?: Snippet;
    /** The control, aligned to the end on wide rows and wrapped below on narrow ones. */
    children?: Snippet;
    /** Detail shown across the full width under the row, such as an inline editor. */
    detail?: Snippet;
    id?: string;
    class?: string;
  }

  let { label, for: control, descriptionId, description, media, badge, children, detail, id, class: className }: Props = $props();
</script>

<div {id} class={cn("py-4", className)}>
  <Field.Field orientation="horizontal" class="flex-wrap gap-x-5 gap-y-3">
    {#if media}<div class="shrink-0">{@render media()}</div>{/if}
    <Field.Content class="min-w-0 basis-56">
      {#if control}
        <Field.Label for={control} class="flex-wrap">{label}{@render badge?.()}</Field.Label>
      {:else}
        <Field.Title class="flex-wrap">{label}{@render badge?.()}</Field.Title>
      {/if}
      {#if typeof description === "string"}
        <Field.Description id={descriptionId} class="[overflow-wrap:anywhere]">{description}</Field.Description>
      {:else if description}
        <Field.Description id={descriptionId} class="[overflow-wrap:anywhere]">{@render description()}</Field.Description>
      {/if}
    </Field.Content>
    {#if children}
      <div class="flex max-w-full shrink-0 flex-wrap items-center gap-2">{@render children()}</div>
    {/if}
  </Field.Field>
  {#if detail}
    <div class="mt-4 min-w-0 [&:not(:has(>:not([hidden])))]:hidden">{@render detail()}</div>
  {/if}
</div>
