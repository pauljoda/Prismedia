<script module lang="ts">
  import { cva, type VariantProps } from "class-variance-authority";

  /** Prismedia sizing and validation variants over the shadcn-svelte Select base. */
  export const selectTriggerVariants = cva("w-full", {
    variants: {
      size: { sm: "h-control-sm px-control-pad text-label", md: "h-control px-control-pad text-control", lg: "h-control-lg px-control-pad-lg text-control" },
      variant: { default: "", error: "border-destructive" },
    },
    defaultVariants: { size: "md", variant: "default" },
  });

  export type SelectSize = NonNullable<VariantProps<typeof selectTriggerVariants>["size"]>;
  export type SelectVariant = NonNullable<VariantProps<typeof selectTriggerVariants>["variant"]>;

  /** A selectable value; annotations convey status without preventing selection. */
  export interface SelectOption {
    value: string;
    label: string;
    annotation?: string;
    disabled?: boolean;
  }
</script>

<script lang="ts">
  import type { Snippet } from "svelte";
  import { cn } from "../lib/utils";
  import * as SelectBase from "../components/ui/select";
  import Badge from "./Badge.svelte";

  interface Props {
    id?: string;
    options: SelectOption[];
    value?: string;
    placeholder?: string;
    disabled?: boolean;
    size?: SelectSize;
    variant?: SelectVariant;
    class?: string;
    ariaLabel?: string;
    ariaDescribedby?: string;
    /** Show the entire selected label when paths or names must be compared. */
    wrap?: boolean;
    onchange?: (value: string) => void;
    optionLeading?: Snippet<[SelectOption]>;
  }

  let {
    id,
    options,
    value = $bindable(),
    placeholder = "Select...",
    disabled = false,
    size = "md",
    variant = "default",
    class: className,
    ariaLabel,
    ariaDescribedby,
    wrap = false,
    onchange,
    optionLeading,
  }: Props = $props();

  let trigger = $state<HTMLButtonElement | null>(null);
  const selectedOption = $derived(options.find((option) => option.value === value));

  function select(next: string) {
    if (next === value) return;
    value = next;
    onchange?.(next);
  }
</script>

<SelectBase.Root type="single" value={value ?? ""} items={options} onValueChange={select} {disabled} allowDeselect={false}>
  <SelectBase.Trigger
    {id}
    bind:ref={trigger}
    aria-label={ariaLabel}
    aria-describedby={ariaDescribedby}
    aria-invalid={variant === "error" || undefined}
    class={cn(selectTriggerVariants({ size, variant }), className)}
  >
    <span class="flex min-w-0 flex-1 items-center gap-2">
      {#if selectedOption && optionLeading}
        {@render optionLeading(selectedOption)}
      {/if}
      <span class={cn("min-w-0", wrap ? "whitespace-normal text-start [overflow-wrap:anywhere]" : "truncate", !selectedOption && "text-muted-foreground")}>
        {selectedOption?.label ?? placeholder}
      </span>
    </span>
  </SelectBase.Trigger>
  <SelectBase.Content
    align="start"
    collisionPadding={8}
    portalProps={{ to: trigger?.closest("dialog") ?? undefined }}
  >
    <SelectBase.Group aria-label={ariaLabel}>
      {#each options as option (option.value)}
        <SelectBase.Item value={option.value} label={option.label} disabled={option.disabled}>
          {#if optionLeading}
            {@render optionLeading(option)}
          {/if}
          <span class="min-w-0 flex-1 [overflow-wrap:anywhere]">{option.label}</span>
          {#if option.annotation}
            <Badge>{option.annotation}</Badge>
          {/if}
        </SelectBase.Item>
      {/each}
    </SelectBase.Group>
  </SelectBase.Content>
</SelectBase.Root>
