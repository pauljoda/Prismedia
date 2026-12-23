<script lang="ts" module>
	import { detailIcon } from "../../../lib/detail-action";
	import { type VariantProps, cva } from "class-variance-authority";

	export const toggleVariants = cva(
		"group/toggle inline-flex cursor-pointer items-center justify-center gap-control-gap rounded-md text-control font-semibold text-text-secondary transition-[background-color,color,transform] duration-fast hover:text-foreground active:translate-y-px active:duration-press disabled:pointer-events-none disabled:opacity-45 [&_svg]:size-icon [&_svg]:pointer-events-none [&_svg]:shrink-0", {
		variants: {
			variant: {
				default: "hover:bg-surface-3 data-[state=on]:paper data-[state=on]:bg-surface-3 data-[state=on]:text-foreground data-[state=on]:shadow-card",
				segment: "text-muted-foreground data-[state=on]:text-foreground",
				outline: "paper bg-surface-3 shadow-card hover:bg-surface-4 data-[state=on]:bg-primary data-[state=on]:text-primary-foreground",
			},
			size: {
				"detail-icon": detailIcon,
				default: "h-control min-w-control px-control-pad has-data-[icon=inline-end]:pr-2 has-data-[icon=inline-start]:pl-2",
				sm: "h-control-sm min-w-control-sm rounded-sm px-control-pad text-label has-data-[icon=inline-end]:pr-1.5 has-data-[icon=inline-start]:pl-1.5 [&_svg:not([class*='size-'])]:size-icon-sm",
				lg: "h-control-lg min-w-control-lg px-control-pad-lg has-data-[icon=inline-end]:pr-2 has-data-[icon=inline-start]:pl-2",
			},
		},
		defaultVariants: {
			variant: "default",
			size: "default",
		},
	});

	export type ToggleVariant = VariantProps<typeof toggleVariants>["variant"];
	export type ToggleSize = VariantProps<typeof toggleVariants>["size"];
	export type ToggleVariants = VariantProps<typeof toggleVariants>;
</script>

<script lang="ts">
	import { Toggle as TogglePrimitive } from "bits-ui";
	import { cn } from "../../../lib/utils";

	let {
		ref = $bindable(null),
		pressed = $bindable(false),
		class: className,
		size = "default",
		variant = "default",
		...restProps
	}: TogglePrimitive.RootProps & {
		variant?: ToggleVariant;
		size?: ToggleSize;
	} = $props();
</script>

<TogglePrimitive.Root
	bind:ref
	bind:pressed
	data-slot="toggle"
	class={cn(toggleVariants({ variant, size }), className)}
	{...restProps}
/>
