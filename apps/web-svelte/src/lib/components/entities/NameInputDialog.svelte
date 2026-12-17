<script lang="ts">
  import type { Snippet } from "svelte";
  import { Loader2, X } from "@lucide/svelte";
  import { Button, Dialog, TextInput } from "@prismedia/ui-svelte";

  interface Props {
    open: boolean;
    title: string;
    initialValue?: string;
    placeholder?: string;
    confirmLabel?: string;
    maxlength?: number;
    /** Optional picker that can fill the same editable value as the text field. */
    picker?: Snippet<[string, (value: string) => void, boolean]>;
    /** Submit handler. May be async; the dialog shows a spinner and surfaces thrown errors. */
    onConfirm: (value: string) => void | Promise<void>;
    onClose: () => void;
    /** Goes back to the name it had before anyone changed it. Without it there is no button for that. */
    onReset?: () => void | Promise<void>;
  }

  let {
    open,
    title,
    initialValue = "",
    placeholder = "Name",
    confirmLabel = "Create",
    maxlength = 120,
    picker,
    onConfirm,
    onClose,
    onReset,
  }: Props = $props();

  let inputRef = $state<HTMLInputElement | null>(null);
  let draft = $state("");
  let busy = $state(false);
  let error = $state<string | null>(null);

  $effect(() => {
    if (open) {
      draft = initialValue;
      error = null;
      busy = false;
    }
  });

  async function confirm() {
    const trimmed = draft.trim();
    if (trimmed) await run(() => onConfirm(trimmed));
  }

  async function run(action: () => void | Promise<void>) {
    if (busy) return;
    busy = true;
    error = null;
    try {
      await action();
      onClose();
    } catch (err) {
      error = err instanceof Error ? err.message : String(err);
      busy = false;
    }
  }
</script>

<Dialog {open} {onClose} initialFocus={() => inputRef} ariaLabel={title} dismissible={!busy} class="w-[min(92vw,26rem)]">
  <form
    method="dialog"
    class="flex flex-col gap-4 p-5"
    onsubmit={(e) => {
      e.preventDefault();
      void confirm();
    }}
  >
    <div class="flex items-start justify-between gap-4">
      <h2 class="min-w-0 [overflow-wrap:anywhere] font-heading text-base font-semibold tracking-wide text-text-primary">{title}</h2>
      <Button
        variant="ghost"
        size="icon"
        onclick={onClose}
        disabled={busy}
        class="shrink-0"
        aria-label="Cancel"
      >
        <X class="h-4 w-4" />
      </Button>
    </div>

    {@render picker?.(draft, value => { draft = value; error = null; }, busy)}
    <TextInput
      bind:ref={inputRef}
      bind:value={draft}
      size="lg"
      aria-label={placeholder}
      {placeholder}
      {maxlength}
      disabled={busy}
    />

    {#if error}
      <p class="text-body-sm text-error-400 [overflow-wrap:anywhere]">{error}</p>
    {/if}

    <div class="flex justify-end gap-2">
      {#if onReset}
        <Button type="button" variant="ghost" size="md" class="mr-auto" onclick={() => void run(onReset)} disabled={busy}>Original name</Button>
      {/if}
      <Button type="button" variant="ghost" size="md" onclick={onClose} disabled={busy}>Cancel</Button>
      <Button type="submit" variant="primary" size="md" disabled={!draft.trim() || busy}>
        {#if busy}
          <Loader2 class="h-4 w-4 animate-spin" />
        {/if}
        {confirmLabel}
      </Button>
    </div>
  </form>
</Dialog>
