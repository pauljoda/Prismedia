<script lang="ts">
  import type { Component } from "svelte";
  import { TextInput } from "@prismedia/ui-svelte";
  import FormField from "./FormField.svelte";

  interface Props {
    value: string;
    onChange: (value: string) => void;
    label?: string;
    icon?: Component;
    helper?: string;
    error?: string;
    required?: boolean;
    disabled?: boolean;
    min?: string;
    max?: string;
    /** Asks for the time as well. */
    time?: boolean;
  }

  let {
    value,
    onChange,
    label,
    icon,
    helper,
    error,
    required = false,
    disabled = false,
    min,
    max,
    time = false,
  }: Props = $props();

  const id = $props.id();

  /** An unfinished date reads as empty. Leaving it shows the date that still counts. */
  function restore({ currentTarget }: FocusEvent & { currentTarget: HTMLInputElement }) {
    if (currentTarget.value !== value) currentTarget.value = value;
  }
</script>

<FormField {label} {icon} {helper} {error} {required} htmlFor={id}>
  <!-- iOS date inputs add native padding outside width:100%; normalize the shell, not the picker. -->
  <TextInput
    {id}
    type={time ? "datetime-local" : "date"}
    {disabled}
    {min}
    {max}
    {value}
    oninput={(e) => onChange((e.currentTarget as HTMLInputElement).value)}
    onblur={restore}
    aria-invalid={error ? "true" : undefined}
    {required}
    aria-describedby={error || helper ? `${id}-message` : undefined}
    class="appearance-none [color-scheme:dark]"
  />
</FormField>
