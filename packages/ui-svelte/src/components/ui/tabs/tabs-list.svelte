<script lang="ts">
	import { Tabs as TabsPrimitive } from "bits-ui";
	import { cn } from "../../../lib/utils";
	import { SelectionGlide } from "../../../motion/selection-glide";

	let {
		ref = $bindable(null),
		class: className,
		...restProps
	}: TabsPrimitive.ListProps = $props();
</script>

<TabsPrimitive.List
	bind:ref
	data-slot="tabs-list"
	class={cn(
		"choice-well group/tabs-list inline-flex w-fit max-w-full items-center gap-0.5 overflow-x-auto overflow-y-hidden overscroll-y-none touch-pan-x scrollbar-hidden text-muted-foreground group-data-[orientation=vertical]/tabs:h-fit group-data-[orientation=vertical]/tabs:flex-col group-data-[orientation=vertical]/tabs:overflow-visible group-data-[orientation=vertical]/tabs:touch-auto",
		className
	)}
	{@attach SelectionGlide.attach}
	{...restProps}
/>
