<script lang="ts">
	import { Textarea } from "../textarea";
	import { cn } from "../../../lib/utils";
	import type { ComponentProps } from "svelte";

	let {
		ref = $bindable(null),
		value = $bindable(),
		class: className,
		...props
	}: ComponentProps<typeof Textarea> = $props();

	// The group draws the well. The field's own grain and shadow have square corners, so they are dropped.
</script>

<Textarea
	bind:ref
	data-slot="input-group-control"
	class={cn("rounded-none border-0 bg-transparent py-2 bg-none! shadow-none! ring-0 disabled:bg-transparent aria-invalid:ring-0   flex-1 resize-none", className)}
	bind:value
	{...props}
/>
