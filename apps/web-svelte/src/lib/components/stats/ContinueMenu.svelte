<script lang="ts">
  import { goto } from "$app/navigation";
  import { CheckCheck, Ellipsis, EyeOff, Info } from "@lucide/svelte";
  import { buttonVariants, DropdownMenu } from "@prismedia/ui-svelte";
  import type { EntityCard } from "$lib/api/entities";
  import { changeContinueVisibility, completeActivity } from "$lib/stats/personal-activity";

  let { item, href, hideNsfw, canComplete, corner = false, onChange, onError }: {
    item: EntityCard;
    href?: string;
    hideNsfw: boolean;
    canComplete: boolean;
    /** A small button for the corner of a card, where the card itself is the main action. */
    corner?: boolean;
    onChange: () => void;
    onError: (message: string) => void;
  } = $props();

  let busy = $state(false);
  async function update(complete: boolean) {
    if (busy) return;
    busy = true;
    onError("");
    try {
      if (complete) await completeActivity(item, hideNsfw);
      else await changeContinueVisibility(item, true, hideNsfw);
      onChange();
    } catch (error) {
      onError(error instanceof Error ? error.message : "Could not update Continue.");
    } finally {
      busy = false;
    }
  }
</script>

<DropdownMenu.Root>
  <DropdownMenu.Trigger disabled={busy} aria-label={`More actions for ${item.title}`}
    class={buttonVariants(corner ? { variant: "ghost", size: "icon-xs" } : { variant: "outline", size: "detail-icon" })}>
    <Ellipsis />
  </DropdownMenu.Trigger>
  <DropdownMenu.Content align="end">
    <DropdownMenu.Group>
      {#if href}
        <DropdownMenu.Item onSelect={() => href && void goto(href)}><Info />View details</DropdownMenu.Item>
      {/if}
      {#if canComplete}
        <DropdownMenu.Item onSelect={() => void update(true)}><CheckCheck />Mark complete</DropdownMenu.Item>
      {/if}
      <DropdownMenu.Item onSelect={() => void update(false)}><EyeOff />Dismiss from Continue</DropdownMenu.Item>
    </DropdownMenu.Group>
  </DropdownMenu.Content>
</DropdownMenu.Root>
