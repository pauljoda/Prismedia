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
    /** Keep editing available while an upload prevents submission. */
    blockSend?: boolean;
    allowEmpty?: boolean;
    onpaste?: (event: ClipboardEvent) => void;
    ondropfiles?: (files: FileList) => void;
    maxLength?: number;
    onsubmit: (text: string) => void;
    onstop?: () => void;
    /** Optional content above the text box, such as a context chip. */
    header?: Snippet;
    /** Optional controls beside the send button, such as a model menu. */
    toolbar?: Snippet;
    /** Runs first on each key press in the text box; preventDefault() skips the built-in handling. */
    onkeydown?: (event: KeyboardEvent) => void;
    class?: string;
    ref?: HTMLTextAreaElement | null;
  }

  let {
    value = $bindable(""),
    placeholder = "Ask anything",
    label = "Message",
    busy = false,
    disabled = false,
    blockSend = false,
    allowEmpty = false,
    onpaste,
    ondropfiles,
    maxLength = 4000,
    onsubmit,
    onstop,
    header,
    toolbar,
    onkeydown,
    class: className,
    ref = $bindable(null),
  }: Props = $props();

  const canSend = $derived(!busy && !disabled && !blockSend && (allowEmpty || value.trim().length > 0));

  function submit() {
    if (!canSend) return;
    const text = value.trim();
    value = "";
    onsubmit(text);
  }
</script>

<form
  ondragover={(event) => { if (ondropfiles && event.dataTransfer?.types.includes("Files")) event.preventDefault(); }}
  ondrop={(event) => {
    if (ondropfiles && event.dataTransfer?.files.length) {
      event.preventDefault();
      ondropfiles(event.dataTransfer.files);
    }
  }}
  data-busy={busy || undefined}
  class={cn("flex flex-col gap-2 rounded-md border border-border-subtle bg-surface-2 p-2 focus-within:border-border-default", className)}
  onsubmit={(event) => {
    event.preventDefault();
    submit();
  }}
>
  {#if header}{@render header()}{/if}
  <div class={cn("flex gap-2", toolbar ? "flex-col" : "items-end")}>
    <Textarea
      {onpaste}
      bind:ref
      bind:value
      rows={1}
      maxlength={maxLength}
      aria-label={label}
      {placeholder}
      {disabled}
      class="max-h-60 min-h-9 resize-none border-0 bg-transparent px-1.5 py-1.5 [field-sizing:content] focus-visible:ring-0"
      onkeydown={(event: KeyboardEvent) => {
        onkeydown?.(event);
        if (event.defaultPrevented) return;
        if (event.key === "Enter" && !event.shiftKey && !event.isComposing) {
          event.preventDefault();
          submit();
        }
      }}
    />
    <div class={cn("flex shrink-0 items-center gap-1", toolbar && "min-w-0")}>
      {#if toolbar}<div class="flex min-w-0 flex-1 items-center gap-1">{@render toolbar()}</div>{/if}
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
  </div>
</form>
