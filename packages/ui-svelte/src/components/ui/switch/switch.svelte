<script lang="ts">
	import { Switch as SwitchPrimitive } from "bits-ui";
	import { cn, type WithoutChildrenOrChild } from "../../../lib/utils";

	let {
		ref = $bindable(null),
		class: className,
		checked = $bindable(false),
		size = "default",
		...restProps
	}: WithoutChildrenOrChild<SwitchPrimitive.RootProps> & {
		size?: "sm" | "default";
	} = $props();
</script>

<SwitchPrimitive.Root
	bind:ref
	bind:checked
	data-slot="switch"
	data-size={size}
	class={cn(
		"peer group/switch relative inline-flex h-6 w-11 shrink-0 cursor-pointer items-center rounded-sm border border-input px-0.5 shadow-well outline-none transition-colors duration-fast aria-invalid:border-destructive data-[state=checked]:border-primary data-[state=checked]:bg-primary data-[state=unchecked]:bg-surface-4 after:absolute after:-inset-x-2 after:-inset-y-3 data-disabled:cursor-not-allowed data-disabled:opacity-50 motion-reduce:transition-none",
		className
	)}
	{...restProps}
>
	<SwitchPrimitive.Thumb
		data-slot="switch-thumb"
		class="pointer-events-none block size-4.5 rounded-xs bg-text-secondary shadow-card transition-transform duration-normal ease-settle data-[state=checked]:translate-x-5 data-[state=checked]:bg-primary-foreground data-[state=unchecked]:translate-x-0 group-data-[size=sm]/switch:size-2.5 group-data-[size=sm]/switch:data-[state=checked]:translate-x-3 motion-reduce:transition-none"
	/>
</SwitchPrimitive.Root>
