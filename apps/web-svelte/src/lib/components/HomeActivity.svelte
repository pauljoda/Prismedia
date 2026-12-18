<script lang="ts">
  import type { Snippet } from "svelte";
  import { SvelteSet } from "svelte/reactivity";
  import ContinueMenu from "$lib/components/stats/ContinueMenu.svelte";
  import { resolve } from "$app/paths";
  import { BookOpen, Headphones, Info, Play } from "@lucide/svelte";
  import { Button, Progress } from "@prismedia/ui-svelte";
  import { paletteFromImage } from "$lib/entities/artwork-palette";
  import { activityContext, describeActivity, type HomeActivity } from "$lib/entities/home-activity";
  import { resumeFromHome } from "$lib/entities/home-resume";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";

  let { entries, hideNsfw, onChange, shortcuts }: {
    entries: HomeActivity[];
    hideNsfw: boolean;
    onChange: () => void;
    shortcuts: Snippet;
  } = $props();
  type Activity = ReturnType<typeof describeActivity>;
  let context = $state.raw<Awaited<ReturnType<typeof activityContext>>>();
  let artworkColor = $state<string>();
  const unavailableCovers = new SvelteSet<string>();
  let failedBackdrop = $state<string>();
  let error = $state("");
  let opening = $state<string>();
  const cards = $derived(entries.map(entry => describeActivity(entry, context)));
  const lead = $derived(cards[0]);
  const wide = $derived(lead.backdrop && failedBackdrop !== lead.backdrop ? lead.backdrop : null);

  $effect(() => {
    const controller = new AbortController();
    context = undefined;
    artworkColor = undefined;
    unavailableCovers.clear();
    void activityContext(entries, hideNsfw, controller.signal).then(result => {
      if (!controller.signal.aborted) context = result;
    });
    return () => controller.abort();
  });

  async function resume(activity: Activity) {
    if (opening) return;
    opening = activity.item.id;
    try {
      await resumeFromHome(activity.item, activity.href, activity.detail);
    } finally {
      opening = undefined;
    }
  }
</script>

{#snippet artwork(card: Activity, large = false)}
  {@const { coverUrl, coverThumbUrl } = card.item}
  {@const sources = large ? [coverUrl, coverThumbUrl] : [coverThumbUrl, coverUrl]}
  {@const src = sources.find(url => url && !unavailableCovers.has(url))}
  {@const Icon = entityKindIcon(card.item.kind)}
  <span class="art" class:large class:unavailable={!src}>
    {#if src}
      <img src={src} alt="" decoding="async" fetchpriority={large ? "high" : "auto"}
        onerror={() => unavailableCovers.add(src)}
        onload={event => {
          if (large && event.currentTarget instanceof HTMLImageElement) artworkColor = paletteFromImage(event.currentTarget)?.background;
        }} />
    {:else}
      <Icon class="size-1/2 text-text-muted" />
    {/if}
  </span>
{/snippet}

{#snippet meter(value: number, label: string, mode?: string)}
  <span class="meter">
    {#if mode}<span>{mode}</span>{/if}
    <Progress class="bg-white/20" {value} aria-label={label} />
    <span aria-hidden="true">{value}%</span>
  </span>
{/snippet}

{#snippet meters(card: Activity)}
  {#if card.percent > 0}
    {@render meter(card.percent, card.reading ? "Reading progress" : "Playback progress", card.secondary ? "Reading" : undefined)}
  {/if}
  {#if card.secondary}
    {@render meter(card.secondary, "Listening progress", "Listening")}
  {/if}
{/snippet}

{#snippet menu(card: Activity)}
  <ContinueMenu item={card.item} href={card.href} {hideNsfw} canComplete={!card.detailsOnly}
    {onChange} onError={message => error = message} />
{/snippet}

<section aria-label="Continue" class="activity">
  <div class="feature" class:cinema={!!wide} class:solo={cards.length === 1} style:--wash={artworkColor ?? "transparent"}>
    {#if wide}
      {@const url = wide}
      <img class="backdrop" src={url} fetchpriority="high" alt="" onerror={() => failedBackdrop = url} />
    {:else}
      <a class="portrait" href={resolve(lead.href as "/")} aria-label={`Details for ${lead.title}`}>
        {@render artwork(lead, true)}
      </a>
    {/if}
    <div class="focus-copy">
      <div class="description">
        <p class="eyebrow">{lead.eyebrow}</p>
        <h1><a href={resolve(lead.href as "/")}>{lead.title}</a></h1>
        {#if lead.subtitle}<p class="byline">{lead.subtitle}</p>{/if}
        {#if lead.position && lead.position !== `${lead.percent}%`}<p class="position">{lead.position}</p>{/if}
        <div class="progress-stack">{@render meters(lead)}</div>
      </div>
      <div class="actions">
        <Button variant="primary" size="detail" class="resume-primary" disabled={!!opening} onclick={() => resume(lead)}>
          {#if lead.detailsOnly}<Info />{:else if lead.reading}<BookOpen />{:else if lead.listening}<Headphones />{:else}<Play />{/if}
          {opening === lead.item.id ? "Opening…" : lead.action}
        </Button>
        {@render menu(lead)}
        {#if cards.length === 1}{@render shortcuts()}{/if}
      </div>
    </div>
    {#if cards.length > 1}
      <div class="companions">
        {#each cards.slice(1) as card (card.item.id)}
          <div class="companion-row">
            <Button variant="ghost" class="companion" disabled={!!opening} onclick={() => resume(card)}
              aria-label={[card.action, card.title, card.subtitle, card.position].filter(Boolean).join(", ")}>
              {@render artwork(card)}
              <span class="context">
                <strong>{card.title}</strong>
                <span class="summary">
                  {#if card.subtitle}<span>{card.subtitle}</span>{/if}
                  {#if card.position && card.position !== `${card.percent}%`}<span>{card.position}</span>{/if}
                </span>
                {@render meters(card)}
              </span>
            </Button>
            {@render menu(card)}
          </div>
        {/each}
        {@render shortcuts()}
      </div>
    {/if}
  </div>
  {#if error}<p role="alert" class="px-5 text-sm text-error-text">{error}</p>{/if}
</section>

<style>
  .activity { container-type: inline-size; margin: -1.25rem -.5rem 0; }
  .feature {
    position: relative; isolation: isolate; display: grid;
    grid-template-columns: minmax(0, 1fr) minmax(0, 1.75fr);
    align-items: center; column-gap: 5cqi; row-gap: 1.75rem;
    padding: 2rem var(--home-inset) 0;
    background: radial-gradient(ellipse at 14% 30%, var(--wash), transparent 53%);
  }
  .cinema { display: flex; flex-direction: column; align-items: stretch; background: none; padding-top: 0; }
  .backdrop, .cinema::before { position: absolute; inset: 0; width: 100%; height: clamp(21rem, 75cqi, 25rem); z-index: -2; object-fit: cover; }
  .cinema::before {
    content: ""; z-index: -1;
    background: linear-gradient(to top, #000 2%, #000c 30%, transparent 75%),
      linear-gradient(to right, #0005, transparent 90%);
  }
  .focus-copy, .description { min-width: 0; }
  .cinema .focus-copy { padding-top: clamp(8rem, 28cqi, 11rem); }
  .portrait, .art { display: block; min-width: 0; }
  .art { width: 3.5rem; flex: none; height: 5rem; display: grid; place-items: center; }
  .art.large { width: 100%; height: auto; max-height: 25rem; }
  .art.unavailable { background: var(--color-surface-2); border-radius: var(--radius-md); }
  .art.large.unavailable { aspect-ratio: 2/3; }
  .art img { display: block; width: 100%; height: 100%; min-height: 0; object-fit: contain; border-radius: var(--radius-md); }
  .large img { height: auto; max-height: 25rem; }
  .eyebrow { color: var(--color-text-primary); font-size: var(--text-caption-compact); font-weight: 600; letter-spacing: .18em; text-transform: uppercase; }
  h1 { font: 700 clamp(1.6rem, 5.2cqi, 4rem)/1.06 var(--font-heading); letter-spacing: -.035em; margin: .55rem 0; text-wrap: balance; overflow-wrap: anywhere; }
  .cinema h1 { font-size: clamp(2.6rem, 5.2cqi, 4rem); }
  .byline, .position { color: var(--color-text-accent); overflow-wrap: anywhere; font-size: clamp(.94rem, 1.65cqi, 1.35rem); }
  .position { margin-top: .4rem; }
  .cinema .byline, .cinema .position { display: inline; }
  .cinema .byline + .position::before { content: " · "; }
  .progress-stack:not(:empty) { margin-top: .75rem; }
  .companion-row { display: flex; align-items: center; gap: var(--spacing-control-gap); min-width: 0; }
  .meter {
    display: flex; align-items: center; gap: var(--spacing-control-gap);
    --progress-fill: var(--color-text-primary);
    color: var(--color-text-secondary);
    font: 500 var(--text-caption)/1.4 var(--font-body);
    font-variant-numeric: tabular-nums;
  }
  .meter :global([data-slot="progress"]) { flex: 1; min-width: 0; }
  .meter + .meter, .context .meter { margin-top: .375rem; }
  .actions { display: flex; gap: var(--spacing-detail-gap); align-items: center; margin-top: 1.25rem; }
  .solo .actions { flex-wrap: wrap; }
  .actions :global(.resume-primary) {
    min-width: 0; height: auto; min-height: var(--spacing-detail-action);
    font-size: 1rem; white-space: normal; padding-block: .5rem; padding-inline: var(--spacing-control-pad-lg); font-weight: 600;
  }
  .companions { display: grid; align-content: end; gap: 1rem; grid-column: 1/-1; min-width: 0; }
  .companions :global(.companion) {
    height: auto; padding: 0; gap: var(--spacing-thumbnail-gap); justify-content: start;
    text-align: left; white-space: normal; min-width: 0; flex: 1;
  }
  .context { display: block; min-width: 0; flex: 1; overflow-wrap: anywhere; }
  .context strong { font: 600 clamp(1rem, 1.4cqi, 1.2rem)/1.25 var(--font-heading); text-wrap: balance; }
  .summary { display: block; font-weight: 400; font-size: var(--text-control); line-height: 1.4; color: var(--color-text-secondary); margin-top: .25rem; text-wrap: pretty; }
  .summary span + span::before { content: " · "; }
  @container (max-width: 35rem) {
    .feature:not(.cinema) { row-gap: 1.25rem; }
    .feature:not(.cinema) .focus-copy { display: contents; }
    .feature:not(.cinema) .actions { grid-column: 1/-1; margin-top: 0; }
    .feature:not(.cinema) .actions :global(.resume-primary) { flex: 1; }
    .solo .actions :global(nav) { flex-basis: 100%; }
  }
  @container (min-width: 40rem) {
    .feature { padding-top: 2.5rem; column-gap: 2rem; }
    .companions { grid-template-columns: repeat(auto-fit, minmax(16rem, 1fr)); gap: 1.25rem; }
    .companions :global(nav) { grid-column: 1/-1; }
    .art.large img { max-height: 21rem; }
    .cinema .focus-copy { padding-top: 7rem; }
  }
  @container (min-width: 54rem) {
    .feature {
      grid-template-columns: 21% minmax(0,1fr) 36%; min-height: clamp(24rem, 38cqi, 32rem);
      padding-block: 2.75rem 1rem; column-gap: 3cqi;
    }
    .feature.solo { grid-template-columns: 21% minmax(0,1fr); }
    .art { width: clamp(4rem, 5.5cqi, 5rem); height: clamp(5rem, 7.5cqi, 7rem); }
    .art.large img { max-height: 25rem; }
    .companions { grid-template-columns: minmax(0, 1fr); grid-column: auto; }
    .cinema { flex-direction: row; align-items: flex-end; justify-content: space-between; }
    .cinema .focus-copy { flex: 1; }
    .cinema .progress-stack { width: 72%; }
    .solo .progress-stack { width: 56%; }
    .cinema:not(.solo) .companions { width: 38%; }
    .cinema .actions :global(.resume-primary) { padding-inline: 2rem; }
    .backdrop, .cinema::before { height: 100%; }
    .cinema::before {
      background: linear-gradient(to right,#000b,transparent 54%,#0009),
        linear-gradient(to top,#000 0%,#000c 18%,transparent 68%),linear-gradient(#000,transparent 15%);
    }
  }
</style>
