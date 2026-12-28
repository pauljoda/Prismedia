<script lang="ts">
	import { Input } from "../input";
	import { cn } from "../../../lib/utils";
	import type { ComponentProps } from "svelte";

	let {
		ref = $bindable(null),
		value = $bindable(),
		class: className,
		...props
	}: ComponentProps<typeof Input> = $props();

	// The group draws the well. The field's own grain and shadow have square corners, so they are dropped.
</script>

<Input
	bind:ref
	data-slot="input-group-control"
	class={cn("rounded-none border-0 bg-transparent bg-none! shadow-none! ring-0 disabled:bg-transparent aria-invalid:ring-0   flex-1", className)}
	bind:value
	{...props}
/>
