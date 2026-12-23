<script lang="ts" module>
	import { type VariantProps, cva } from "class-variance-authority";

	export const badgeVariants = cva("group/badge paper inline-flex min-h-badge w-fit shrink-0 items-center justify-center gap-control-gap-sm overflow-hidden whitespace-nowrap rounded-sm px-2 py-0.5 text-label font-semibold transition-colors has-data-[icon=inline-end]:pr-1.5 has-data-[icon=inline-start]:pl-1.5 [&_svg]:size-icon-sm! [&>svg]:pointer-events-none", {
		variants: {
			variant: {
				default: "bg-primary text-primary-foreground [a]:hover:bg-accent-100",
				secondary: "bg-surface-3 text-text-primary shadow-card [a]:hover:bg-surface-4",
				destructive: "bg-error-muted text-error-text",
				outline: "bg-surface-2 text-text-secondary shadow-card [a]:hover:bg-surface-3",
				ghost: "bg-none text-text-secondary hover:bg-surface-3",
				link: "bg-none text-text-primary underline-offset-4 hover:underline",
				success: "bg-success-muted text-success-text",
				warning: "bg-warning-muted text-warning-text",
				error: "bg-error-muted text-error-text",
				info: "bg-info-muted text-info-text",
			},
		},
		defaultVariants: {
			variant: "default",
		},
	});

	export type BadgeVariant = VariantProps<typeof badgeVariants>["variant"];
</script>

<script lang="ts">
	import { cn, type WithElementRef } from "../../../lib/utils";
	import type { HTMLAttributes } from "svelte/elements";

	let {
		ref = $bindable(null),
		class: className,
		variant = "default",
		children,
		...restProps
	}: WithElementRef<HTMLAttributes<HTMLSpanElement>, HTMLSpanElement> & {
		variant?: BadgeVariant;
	} = $props();
</script>

<span
	bind:this={ref}
	data-slot="badge"
	class={cn(badgeVariants({ variant }), className)}
	{...restProps}
>
	{@render children?.()}
</span>
