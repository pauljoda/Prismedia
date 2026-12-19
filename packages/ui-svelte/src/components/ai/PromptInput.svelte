<!--
  Message composer. Enter sends and Shift+Enter adds a line. While a reply is running the send
  button becomes Stop, so the core action never depends on a keyboard shortcut or hover.
-->
<script lang="ts">
  import { ArrowUp, Square } from "@lucide/svelte";
  import type { Snippet } from "svelte";
  import { cn } from "../../lib/utils";
  import Button from "../../primitives/Button.svelte";
  import Textarea from "../ui/textarea/textarea.svelte";

  interface Props {
    value?: string;
    placeholder?: string;
    label?: string;
    busy?: boolean;
    disabled?: boolean;
    maxLength?: number;
    onsubmit: (text: string) => void;
    onstop?: () => void;
    /** Optional content above the text box, such as a context chip. */
    header?: Snippet;
    class?: string;
    ref?: HTMLTextAreaElement | null;
  }

  let {
    value = $bindable(""),
    placeholder = "Ask anything",
    label = "Message",
    busy = false,
    disabled = false,
    maxLength = 4000,
    onsubmit,
    onstop,
    header,
    class: className,
    ref = $bindable(null),
  }: Props = $props();

  const canSend = $derived(!busy && !disabled && value.trim().length > 0);

  function submit() {
    if (!canSend) return;
    const text = value.trim();
    value = "";
    onsubmit(text);
  }
</script>

<form
  class={cn("flex flex-col gap-2 rounded-md border border-border-subtle bg-surface-2 p-2 focus-within:border-border-default", className)}
  onsubmit={(event) => {
    event.preventDefault();
    submit();
  }}
>
  {#if header}{@render header()}{/if}
  <div class="flex items-end gap-2">
    <Textarea
      bind:ref
      bind:value
      rows={1}
      maxlength={maxLength}
      aria-label={label}
      {placeholder}
      {disabled}
      class="max-h-40 min-h-9 resize-none border-0 bg-transparent px-1.5 py-1.5 focus-visible:ring-0"
      onkeydown={(event: KeyboardEvent) => {
        if (event.key === "Enter" && !event.shiftKey && !event.isComposing) {
          event.preventDefault();
          submit();
        }
      }}
    />
    {#if busy && onstop}
      <Button type="button" variant="outline" size="icon-sm" aria-label="Stop" onclick={() => onstop?.()}>
        <Square class="size-3.5" />
      </Button>
    {:else}
      <Button type="submit" size="icon-sm" aria-label="Send" disabled={!canSend}>
        <ArrowUp class="size-4" />
      </Button>
    {/if}
  </div>
</form>
