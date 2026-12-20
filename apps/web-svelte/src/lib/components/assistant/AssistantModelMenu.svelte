<script lang="ts">
  import { Check, ChevronUp, CircleUserRound, KeyRound, Layers, SlidersHorizontal, Star } from "@lucide/svelte";
  import { Badge, Button, Popover, SearchInput, Select, ToggleGroup, cn } from "@prismedia/ui-svelte";
  import type { AssistantChatModelOption } from "$lib/api/generated/model";
  import { useSession } from "$lib/stores/session.svelte";
  import { CAPABILITY_LABELS, EFFORT_LABELS, formatTokens, formatUsd, groupByLab, modelKey, modelLab } from "$lib/components/settings/assistant/assistant-models";
  import { ASSISTANT_MODEL_CAPABILITY } from "$lib/api/generated/codes";
  import { BILLING_LABELS, type AssistantBilling } from "$lib/components/settings/assistant/assistant-providers";
  import AssistantLabMark from "./AssistantLabMark.svelte";

  let { disabled = false, options, selected, effort = null, defaultEffort = null, onchoose, onopen, placeholder = "Choose model",
    compact = false, reasoning = true }: {
    disabled?: boolean;
    options: AssistantChatModelOption[];
    selected: AssistantChatModelOption | null;
    effort?: string | null;
    defaultEffort?: string | null;
    onchoose: (option: AssistantChatModelOption, effort: string | null) => void;
    onopen?: () => void;
    placeholder?: string;
    compact?: boolean;
    reasoning?: boolean;
  } = $props();
  const filters: { label: string; price?: boolean; test: (model: AssistantChatModelOption) => boolean }[] = [
    { label: "Under $1 input / 1M", price: true, test: model => model.promptPricePerMillion != null && Number(model.promptPricePerMillion) < 1 },
    { label: "Free", price: true, test: model => model.promptPricePerMillion != null && model.completionPricePerMillion != null
      && Number(model.promptPricePerMillion) === 0 && Number(model.completionPricePerMillion) === 0 },
    { label: "128K+ context", test: (model: AssistantChatModelOption) => Number(model.contextLength) >= 128000 },
    ...CAPABILITY_LABELS.map(([code, label]) => ({
      label: code === ASSISTANT_MODEL_CAPABILITY.tools ? "Verified tools" : label,
      test: (model: AssistantChatModelOption) => model.capabilities.includes(code),
    })),
  ];
  const session = useSession();
  let open = $state(false);
  let query = $state("");
  let input = $state<HTMLInputElement | null>(null);
  let lab = $state<string | null>(null);
  let starred = $state(false);
  let showFilters = $state(false);
  let enabled = $state<number[]>([]);
  let cheapest = $state(false);
  let mode = $state<AssistantBilling | null>(null);
  let connection = $state("");
  let initialSelection = $state<string | null>(null);
  const allModes = "all";
  const modeIcons = { plan: CircleUserRound, api: KeyRound };

  function source(option: AssistantChatModelOption): AssistantBilling {
    return option.usesChatGptPlan ? "plan" : "api";
  }

  const connections = $derived.by(() => {
    const unique = new Map<string, AssistantChatModelOption>();
    for (const option of options) unique.set(option.providerId, option);
    return [...unique.values()].sort((a, b) => a.providerName.localeCompare(b.providerName));
  });
  const modes = $derived((Object.keys(BILLING_LABELS) as AssistantBilling[])
    .filter(kind => connections.some(item => source(item) === kind)));
  const providers = $derived(connections.filter(item => !mode || source(item) === mode));
  const showConnections = $derived(providers.length > 1 || !!connection);
  const selectedSource = $derived(selected && source(selected));
  const inScope = (option: AssistantChatModelOption) =>
    (!mode || source(option) === mode) && (!connection || option.providerId === connection);
  const scoped = $derived(options.filter(inScope));
  const planOnly = $derived(scoped.length > 0 && scoped.every(item => item.usesChatGptPlan));
  const switching = $derived(selected && !inScope(selected));

  function selectMode(value: string) {
    if (!value) return;
    filterConnections(modes.find(item => item === value) ?? null);
  }

  // Browsing a different connection never changes the model used for the next message.
  function filterConnections(next: AssistantBilling | null, id = "") {
    mode = next;
    connection = id;
    lab = null;
    // Price filters have no meaning for personal plans.
    if (planOnly) {
      cheapest = false;
      enabled = enabled.filter(index => !filters[index].price);
    }
  }

  function clear() {
    filterConnections(null);
    query = "";
    starred = false;
    cheapest = false;
    enabled = [];
    showFilters = false;
  }
  let favorites = $state<string[]>([]);
  const storageKey = $derived(`prismedia-model-favorites-${session.user?.id}`);
  const groups = $derived(groupByLab(scoped));
  const effective = $derived(effort ?? (selected?.isDefault ? defaultEffort : null));
  const visible = $derived.by(() => {
    const terms = query.trim().toLowerCase().split(/\s+/);
    const models = scoped.filter(option => {
      if (starred && !favorites.includes(modelKey(option))) return false;
      if (!enabled.every(index => filters[index].test(option))) return false;
      const maker = modelLab(option);
      if (lab && maker.key !== lab) return false;
      const haystack = [maker.label, option.name, option.model, option.providerName, BILLING_LABELS[source(option)], ...option.capabilities].join(" ").toLowerCase();
      return terms.every(term => haystack.includes(term));
    });
    const rate = (value: number | string | null) => value == null ? Infinity : Number(value);
    return models.sort((a, b) => cheapest
      ? rate(a.promptPricePerMillion) - rate(b.promptPricePerMillion) || rate(a.completionPricePerMillion) - rate(b.completionPricePerMillion)
      : Number(modelKey(b) === initialSelection) - Number(modelKey(a) === initialSelection)
        || Number(b.isDefault) - Number(a.isDefault) || Number(favorites.includes(modelKey(b))) - Number(favorites.includes(modelKey(a)))
        || modelLab(a).label.localeCompare(modelLab(b).label) || a.name.localeCompare(b.name));
  });

  function shortName(option: AssistantChatModelOption) {
    const colon = option.name.indexOf(": ");
    return colon > 0 ? option.name.slice(colon + 2) : option.name;
  }

  function price(option: AssistantChatModelOption) {
    if (option.usesChatGptPlan) return BILLING_LABELS.plan;
    const { promptPricePerMillion: prompt, completionPricePerMillion: completion } = option;
    if (prompt == null && completion == null) return "Price unavailable";
    const rate = (value: number | string | null) => value == null ? "?" : formatUsd(Number(value));
    return `${rate(prompt)} in · ${rate(completion)} out`;
  }

  function toggleFavorite(key: string) {
    favorites = favorites.includes(key) ? favorites.filter(id => id !== key) : [...favorites, key];
    try { localStorage.setItem(storageKey, JSON.stringify(favorites)); } catch { /* Retain in memory. */ }
  }

  function opened(value: boolean) {
    if (!value) return;
    clear();
    initialSelection = selected && modelKey(selected);
    try {
      const saved = JSON.parse(localStorage.getItem(storageKey) ?? "[]");
      if (Array.isArray(saved)) favorites = saved.filter(id => typeof id === "string");
    } catch { /* Local storage is optional. */ }
    onopen?.();
  }
</script>

<Popover.Root bind:open onOpenChange={opened}>
  <Popover.Trigger {disabled}>
    {#snippet child({ props })}
      <Button {...props} variant={compact ? "ghost" : "outline"} size={compact ? "xs" : "sm"}
        class={cn("min-w-0 shrink gap-1.5 text-text-secondary", compact ? "h-7 px-1.5 text-xs" : "w-full justify-start font-normal")}
        title={selected ? `${selected.name} · ${selected.providerName}` : placeholder}
        aria-label={selected ? `Choose model, ${selected.name} on ${selected.providerName}, ${BILLING_LABELS[source(selected)]}` : "Choose model"}>
        {#if selected}
          <AssistantLabMark lab={modelLab(selected)} size="sm" />
          <span class="truncate">{shortName(selected)}</span>
          {#if effective && compact}<span class="hidden shrink-0 text-text-muted @min-[23rem]:inline">{EFFORT_LABELS[effective] ?? effective}</span>{/if}
          {#if compact && selectedSource}
            {@const Mark = modeIcons[selectedSource]}
            <Badge variant="outline" class="gap-1 px-1 py-0 text-[0.6875rem] text-text-secondary @min-[32rem]:max-w-[46%]">
              <Mark aria-hidden="true" />
              {selectedSource === "plan" ? "Plan" : "API"}
              <span class="hidden truncate @min-[32rem]:inline">· {selected.providerName}</span>
            </Badge>
          {/if}
        {:else}{placeholder}{/if}
        <ChevronUp class="ml-auto size-3 shrink-0" />
      </Button>
    {/snippet}
  </Popover.Trigger>
  <Popover.Content side="top" align="start" class={cn("h-[min(30rem,78dvh)] gap-0 overflow-hidden p-0", reasoning ? "w-[43rem]" : "w-[33rem]")}
    aria-label="Choose model and reasoning" onOpenAutoFocus={(event) => { event.preventDefault(); input?.focus(); }}>
    {#if modes.length > 1 || showConnections}
      <div class="flex shrink-0 flex-col gap-1.5 border-b border-border-subtle p-2 sm:flex-row sm:items-center">
        {#if modes.length > 1}
          <ToggleGroup.Root type="single" size="sm" spacing={0.5} aria-label="Filter by billing"
            class="w-full bg-surface-1 p-0.5 sm:w-fit"
            bind:value={() => mode ?? allModes, selectMode}>
            {#each [null, ...modes] as kind (kind)}
              <ToggleGroup.Item value={kind ?? allModes}
                class="flex-auto gap-1.5 px-1.5 text-xs text-text-secondary data-[state=on]:bg-surface-3 data-[state=on]:text-text-primary sm:px-3">
                {#if kind}
                  {@const Mark = modeIcons[kind]}
                  <Mark class="hidden size-3.5 min-[390px]:inline" aria-hidden="true" />{BILLING_LABELS[kind]}
                {:else}All{/if}
              </ToggleGroup.Item>
            {/each}
          </ToggleGroup.Root>
        {/if}
        {#if showConnections}
          <div class="min-w-0 flex-1">
            <Select size="sm" ariaLabel="Filter by connection" value={connection} placeholder="All connections"
              options={[{ value: "", label: "All connections" }, ...providers.map(item => ({ value: item.providerId, label: item.providerName }))]}
              onchange={id => filterConnections(mode, id)} />
          </div>
        {/if}
      </div>
    {/if}
    <div class="flex min-h-0 flex-1">
      <nav class="menu-scroll labs flex w-12 shrink-0 flex-col items-center gap-1 overflow-y-auto border-r border-border-subtle py-2" aria-label="Model labs">
        <Button variant="ghost" size="icon-sm" aria-label="All models" title="All models" aria-pressed={!lab && !starred}
          class="aria-pressed:bg-surface-3" onclick={() => { lab = null; starred = false; }}><Layers class="size-4" /></Button>
        <Button variant="ghost" size="icon-sm" aria-label="Favorites" title="Favorites" aria-pressed={starred}
          class="aria-pressed:bg-surface-3" onclick={() => { lab = null; starred = true; }}><Star class="size-4 fill-current" /></Button>
        <div class="my-1 w-7 border-b border-border-subtle"></div>
        {#each groups as group (group.lab.key)}
          <Button variant="ghost" size="icon-sm" title={group.lab.label} aria-label={group.lab.label} aria-pressed={lab === group.lab.key}
            class="aria-pressed:bg-surface-3" onclick={() => { lab = group.lab.key; starred = false; }}>
            <AssistantLabMark lab={group.lab} />
          </Button>
        {/each}
      </nav>
      <div class="flex min-h-0 min-w-0 flex-1 flex-col sm:flex-row">
        <div class="flex min-h-0 min-w-0 flex-1 flex-col">
          <div class="flex items-center gap-1 border-b border-border-subtle p-2">
            <div class="min-w-0 flex-1">
              <SearchInput bind:value={query} bind:element={input} ariaLabel="Search models" placeholder="Search models…" />
            </div>
            <Button variant="ghost" size="sm" title="Filter and sort models" aria-label="Filters" aria-expanded={showFilters}
              class={cn("gap-1 px-2", (enabled.length || showFilters || cheapest) && "bg-surface-3")} onclick={() => (showFilters = !showFilters)}>
              <SlidersHorizontal class="size-4" /><span class="hidden sm:inline">Filters</span>{(enabled.length + Number(cheapest)) || ""}
            </Button>
          </div>
          {#if showFilters}
            <div class="menu-scroll flex max-h-[38%] shrink-0 flex-wrap gap-1 overflow-y-auto border-b border-border-subtle p-2">
              {#if !planOnly}
                <Button variant="outline" size="xs" aria-pressed={cheapest} class="gap-1 font-normal aria-pressed:bg-surface-3"
                  onclick={() => (cheapest = !cheapest)}>
                  {#if cheapest}<Check class="size-3" />{/if}Lowest input price first
                </Button>
              {/if}
              {#each filters as filter, i (filter.label)}
                {#if !planOnly || !filter.price}
                  <Button variant="outline" size="xs" aria-pressed={enabled.includes(i)} class="gap-1 font-normal aria-pressed:bg-surface-3"
                    onclick={() => enabled = enabled.includes(i) ? enabled.filter(n => n !== i) : [...enabled, i]}>
                    {#if enabled.includes(i)}<Check class="size-3" />{/if}{filter.label}
                  </Button>
                {/if}
              {/each}
            </div>
          {/if}
          <div class="menu-scroll min-h-0 flex-1 overflow-y-auto p-1.5" aria-label="Available models" role="group">
            {#each visible as option (modelKey(option))}
              {@const active = selected && modelKey(selected) === modelKey(option)}
              {@const favorite = favorites.includes(modelKey(option))}
              <div class={cn("flex items-center rounded-sm pr-1 hover:bg-surface-2", active && "bg-surface-3")}>
                <Button variant="ghost" class="h-auto min-w-0 flex-1 justify-start gap-2 px-2 py-2 text-left hover:bg-transparent"
                  aria-pressed={!!active} title={option.model} onclick={() => { if (!active) onchoose(option, null); if (!reasoning) open = false; }}>
                  <AssistantLabMark lab={modelLab(option)} size="sm" />
                  <span class="flex min-w-0 flex-1 flex-col gap-0.5">
                    <span class="flex items-center gap-1.5">
                      <span class="min-w-0 whitespace-normal [overflow-wrap:anywhere]">{shortName(option)}</span>
                      {#if active}<Check class="size-3.5 shrink-0" />{/if}
                    </span>
                    <span class="text-xs font-normal whitespace-normal text-text-secondary tabular-nums">{price(option)}</span>
                    <span class="text-[0.6875rem] font-normal whitespace-normal text-text-muted [overflow-wrap:anywhere]">
                      {#if !option.usesChatGptPlan && modes.length > 1}API · {/if}{option.providerName}{option.isDefault ? " · Default" : ""}{option.contextLength ? ` · ${formatTokens(Number(option.contextLength))}` : ""}{option.capabilitiesKnown === false ? " · Tools unverified" : ""}
                    </span>
                  </span>
                </Button>
                <Button variant="ghost" size="icon-sm" aria-label={`Favorite ${option.name} on ${option.providerName}`} aria-pressed={favorite}
                  onclick={() => toggleFavorite(modelKey(option))}>
                  <Star class={cn("size-3.5 text-text-muted", favorite && "fill-current text-[var(--color-material-spectrum-yellow)]")} />
                </Button>
              </div>
            {:else}
              <p class="p-4 text-sm text-text-secondary">{starred && !favorites.length ? "Star a model to keep it here." : "No matches in this group."}</p>
            {/each}
          </div>
        </div>
        {#if reasoning}
          <section class="menu-scroll shrink-0 border-t border-border-subtle p-2 sm:w-48 sm:overflow-y-auto sm:border-t-0 sm:border-l" aria-label="Reasoning">
            {#if switching}
              <div class="px-1 text-xs text-text-secondary sm:p-2" role="status">
                Choose a model to switch connections.
                <span class="block truncate text-text-muted sm:mt-2 sm:whitespace-normal sm:[overflow-wrap:anywhere]">Still using {selected?.providerName}</span>
              </div>
            {:else}
              <div class="mb-1 flex items-center gap-2 px-1 text-xs text-text-secondary sm:mb-2 sm:flex-col sm:items-start sm:border-b sm:border-border-subtle sm:p-2">
                {#if selected}
                  <span class="hidden max-w-full text-text-muted [overflow-wrap:anywhere] sm:block">{selected.providerName}</span>
                {/if}
                <span>Reasoning</span>
                {#if selected}<span class="truncate text-text-muted sm:max-w-full">{shortName(selected)}</span>{/if}
              </div>
              {#if selected}
                {@const current = selected}
                <div class="menu-scroll flex gap-0.5 overflow-x-auto sm:flex-col">
                  {#each [null, ...current.reasoningEfforts] as code (code)}
                    {@const checked = effort === code}
                    <Button variant="ghost" size="sm" class="shrink-0 justify-between gap-2 font-normal aria-pressed:bg-surface-3"
                      aria-pressed={checked} onclick={() => onchoose(current, code)}>
                      {code ? EFFORT_LABELS[code] ?? code : current.isDefault && defaultEffort
                        ? `Default · ${EFFORT_LABELS[defaultEffort]}` : "Default"}
                      {#if checked}<Check class="size-3.5" />{/if}
                    </Button>
                  {/each}
                </div>
                {#if selected.contextLength}
                  <p class="mt-3 hidden px-2 font-mono text-mono-sm text-text-muted sm:block">{formatTokens(Number(selected.contextLength))} context</p>
                {/if}
              {:else}
                <p class="p-1 text-xs text-text-muted">Select a model first.</p>
              {/if}
            {/if}
          </section>
        {/if}
      </div>
    </div>
    <footer class="flex shrink-0 items-center justify-between gap-2 border-t border-border-subtle px-3 py-2 text-xs text-text-secondary">
      <span>{visible.length} {visible.length === 1 ? "model" : "models"}{visible.some(item => !item.usesChatGptPlan) ? " · USD per 1M tokens" : ""}</span>
      {#if mode || connection || query || lab || starred || enabled.length || cheapest}
        <Button size="xs" variant="ghost" class="ml-auto" onclick={clear}>Reset</Button>
      {/if}
      <Button size="xs" variant="secondary" onclick={() => (open = false)}>{switching ? "Close" : "Done"}</Button>
    </footer>
  </Popover.Content>
</Popover.Root>

<style>
  .menu-scroll {
    overscroll-behavior: contain;
    scrollbar-width: thin;
    scrollbar-color: rgb(184 190 198 / 24%) transparent;
  }
  @supports selector(::-webkit-scrollbar) {
    .menu-scroll { scrollbar-width: auto; scrollbar-color: auto; }
    .menu-scroll::-webkit-scrollbar { width: 4px; height: 4px; }
    .labs::-webkit-scrollbar { width: 2px; }
    .menu-scroll::-webkit-scrollbar-track { background: transparent; }
    .menu-scroll::-webkit-scrollbar-thumb { background: rgb(184 190 198 / 24%); border-radius: var(--radius-xs); }
    .menu-scroll::-webkit-scrollbar-thumb:hover { background: rgb(184 190 198 / 50%); }
  }
</style>
