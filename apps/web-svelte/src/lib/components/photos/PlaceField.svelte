<script lang="ts">
  import { ChoicePicker } from "@prismedia/ui-svelte";
  import { searchPlaces, type Place } from "$lib/api/photo-map";
  import { FormField } from "$lib/components/forms";

  /** Finds a town by name. Towns are looked up on this server, never elsewhere. */
  interface Props {
    disabled?: boolean;
    /** A short remark beside the label. */
    note?: string;
    onChange: (place: Place | null) => void;
    value: Place | null;
  }

  let { disabled = false, note, onChange, value }: Props = $props();

  const SEARCH_DELAY_MS = 150;
  const LABEL = "Place";

  const id = $props.id();

  let open = $state(false);
  let query = $state("");
  let found = $state.raw<Place[]>([]);
  let searching = $state(false);
  let error = $state<string | null>(null);
  let attempt = $state(0);

  const text = $derived(query.trim());

  $effect(() => {
    void attempt;
    found = [];
    error = null;
    const wanted = open && text.length > 0;
    searching = wanted;
    if (!wanted) return;
    const abort = new AbortController();
    const timer = window.setTimeout(() => {
      searchPlaces(text, { signal: abort.signal })
        .then((places) => (found = places))
        .catch((cause: unknown) => {
          if (!abort.signal.aborted) error = cause instanceof Error ? cause.message : String(cause);
        })
        .finally(() => {
          if (!abort.signal.aborted) searching = false;
        });
    }, SEARCH_DELAY_MS);
    return () => {
      window.clearTimeout(timer);
      abort.abort();
    };
  });

  const keyOf = ({ latitude, longitude }: Place) => `${latitude},${longitude}`;

  /** The town with its region and country. Cities often share their region's name, which is enough once. */
  function nameOf(place: Place): string {
    const { name, area } = place;
    if (!name) return area || keyOf(place);
    return area === name || area.startsWith(`${name}, `) ? area : [name, area].filter(Boolean).join(", ");
  }
</script>

<FormField label={note ? `${LABEL} · ${note}` : LABEL} htmlFor={id}>
  <ChoicePicker
    {id}
    label={LABEL}
    placeholder="Choose a town"
    {disabled}
    loading={searching}
    {error}
    emptyText={text ? "No towns found" : "Type a town"}
    options={found.map((place) => ({ value: keyOf(place), label: place.name ?? "", description: place.area }))}
    selected={value ? [{ value: keyOf(value), label: nameOf(value) }] : []}
    bind:open
    bind:query
    onSelect={(key) => onChange(found.find((place) => keyOf(place) === key) ?? null)}
    onRemove={() => onChange(null)}
    onRetry={() => (attempt += 1)}
  />
</FormField>
