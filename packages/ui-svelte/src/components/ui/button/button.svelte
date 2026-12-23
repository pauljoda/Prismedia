<script lang="ts" module>
	import { detailAction, detailIcon } from "../../../lib/detail-action";
	import { type VariantProps, cva } from "class-variance-authority";
	import { cn, type WithElementRef } from "../../../lib/utils";
	import type { HTMLButtonAttributes } from "svelte/elements";

	export const buttonVariants = cva("group/button inline-flex shrink-0 items-center justify-center rounded-md bg-clip-padding font-body text-control font-semibold whitespace-nowrap select-none transition-[background-color,color,box-shadow,transform,opacity] duration-fast ease-default active:not-aria-[haspopup]:translate-y-px active:not-aria-[haspopup]:scale-[0.985] active:duration-press aria-invalid:ring-2 aria-invalid:ring-destructive disabled:pointer-events-none disabled:opacity-45 [&_svg]:pointer-events-none [&_svg]:shrink-0 [&_svg:not([class*='size-'])]:size-icon", {
		variants: {
			variant: {
				default: "paper bg-primary text-primary-foreground shadow-card hover:bg-accent-100",
				outline: "paper bg-surface-3 text-text-primary shadow-card hover:bg-surface-4 aria-expanded:bg-surface-4",
				secondary: "paper bg-surface-3 text-text-primary shadow-card hover:bg-surface-4 aria-expanded:bg-surface-4",
				ghost: "text-text-secondary hover:bg-surface-3 hover:text-text-primary aria-expanded:bg-surface-3 aria-expanded:text-text-primary",
				destructive: "paper bg-error-muted text-error-text shadow-card hover:bg-paper-coral-mid hover:text-text-primary",
				link: "text-text-primary underline-offset-4 hover:underline",
			},
			size: {
				detail: detailAction,
				"detail-icon": detailIcon,
				default: "h-control gap-control-gap px-control-pad has-data-[icon=inline-end]:pr-2 has-data-[icon=inline-start]:pl-2",
				xs: "relative pointer-coarse:after:absolute pointer-coarse:after:-inset-1.5 pointer-coarse:after:content-[''] h-control-xs gap-control-gap-sm rounded-sm px-2 text-caption in-data-[slot=button-group]:rounded-sm has-data-[icon=inline-end]:pr-1.5 has-data-[icon=inline-start]:pl-1.5 [&_svg:not([class*='size-'])]:size-icon-sm",
				sm: "relative pointer-coarse:after:absolute pointer-coarse:after:-inset-0.5 pointer-coarse:after:content-[''] h-control-sm gap-control-gap-sm rounded-sm px-control-pad text-label in-data-[slot=button-group]:rounded-sm has-data-[icon=inline-end]:pr-1.5 has-data-[icon=inline-start]:pl-1.5 [&_svg:not([class*='size-'])]:size-icon-sm",
				lg: "h-control-lg gap-control-gap px-control-pad-lg has-data-[icon=inline-end]:pr-3 has-data-[icon=inline-start]:pl-3",
				icon: "size-control",
				"icon-xs": "relative pointer-coarse:after:absolute pointer-coarse:after:-inset-1.5 pointer-coarse:after:content-[''] size-control-xs rounded-sm in-data-[slot=button-group]:rounded-sm [&_svg:not([class*='size-'])]:size-icon-sm",
				"icon-sm": "relative pointer-coarse:after:absolute pointer-coarse:after:-inset-0.5 pointer-coarse:after:content-[''] size-control-sm rounded-sm in-data-[slot=button-group]:rounded-sm",
				"icon-lg": "size-control-lg",
			},
		},
		defaultVariants: {
			variant: "default",
			size: "default",
		},
	});

	export type ButtonVariant = VariantProps<typeof buttonVariants>["variant"];
	export type ButtonSize = VariantProps<typeof buttonVariants>["size"];

	export type ButtonProps = WithElementRef<HTMLButtonAttributes, HTMLButtonElement> & {
			variant?: ButtonVariant;
			size?: ButtonSize;
		};
</script>

<script lang="ts">
	let {
		class: className,
		variant = "default",
		size = "default",
		ref = $bindable(null),
		type = "button",
		disabled,
		children,
		...restProps
	}: ButtonProps = $props();
</script>

	<button
		bind:this={ref}
		data-slot="button"
		class={cn(buttonVariants({ variant, size }), className)}
		{type}
		{disabled}
		{...restProps}
	>
		{@render children?.()}
	</button>
