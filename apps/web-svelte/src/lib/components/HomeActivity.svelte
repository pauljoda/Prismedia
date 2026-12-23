<script lang="ts">
  import type { Snippet } from "svelte";
  import { SvelteSet } from "svelte/reactivity";
  import ContinueMenu from "$lib/components/stats/ContinueMenu.svelte";
  import { resolve } from "$app/paths";
  import { BookOpen, Headphones, Info, Play } from "@lucide/svelte";
  import { Button, PaperCut, PaperFan, Progress } from "@prismedia/ui-svelte";
  import { describeActivity, type ActivityContext, type HomeActivity } from "$lib/entities/home-activity";
  import { resumeFromHome } from "$lib/entities/home-resume";
  import { entityPaper } from "$lib/entities/entity-paper";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";

  let { entries, context, hideNsfw, onChange, shortcuts }: {
    entries: HomeActivity[];
    /** Details behind the entries; absent only while a slow server is still answering. */
    context: ActivityContext | undefined;
    hideNsfw: boolean;
    onChange: () => void;
    shortcuts: Snippet;
  } = $props();
  type Activity = ReturnType<typeof describeActivity>;
  const unavailableCovers = new SvelteSet<string>();
  let failedBackdrop = $state<string>();
  let error = $state("");
  let opening = $state<string>();
  const cards = $derived(entries.map(entry => describeActivity(entry, context)));
  const lead = $derived(cards[0]);
  const wide = $derived(lead.backdrop && failedBackdrop !== lead.backdrop ? lead.backdrop : null);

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
  <span class="art" class:large class:unavailable={!src}>
    {#if src}
      <img src={src} alt="" decoding="async" fetchpriority={large ? "high" : "auto"}
        onerror={() => unavailableCovers.add(src)} />
    {:else}
      <PaperFan title={card.title} />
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

{#snippet menu(card: Activity, corner = false)}
  <ContinueMenu item={card.item} href={card.href} {hideNsfw} canComplete={!card.detailsOnly} {corner}
    {onChange} onError={message => error = message} />
{/snippet}

<section aria-label="Continue" class="activity">
  {#key lead.item.id}
    {@const KindIcon = entityKindIcon(lead.item.kind)}
    <div class="feature" class:cinema={!!wide} style={entityPaper(lead.item.kind).style}>
      {#if wide}
        {@const url = wide}
        <img class="backdrop" src={url} fetchpriority="high" alt="" onerror={() => failedBackdrop = url} />
      {/if}
      <div class="title-sheet">
        <PaperCut at="var(--cut-at)" sheets={4} />
        {#if !wide}
          <a class="portrait" href={resolve(lead.href as "/")} aria-label={`Details for ${lead.title}`}>
            {@render artwork(lead, true)}
          </a>
        {/if}
        <div class="focus-copy">
          <h1><a href={resolve(lead.href as "/")}>{lead.title}</a></h1>
          <p class="facts">
            <KindIcon class="size-[1.15rem] shrink-0" color="var(--entity-accent)" aria-hidden="true" />
            <span class="sr-only">{lead.eyebrow}</span>
            {#if lead.subtitle}<span>{lead.subtitle}</span>{/if}
            {#if lead.position && lead.position !== `${lead.percent}%`}<span>{lead.position}</span>{/if}
          </p>
          <div class="actions">
            <Button variant="primary" size="detail" class="resume-primary" disabled={!!opening} onclick={() => resume(lead)}>
              {#if lead.detailsOnly}<Info />{:else if lead.reading}<BookOpen />{:else if lead.listening}<Headphones />{:else}<Play />{/if}
              {opening === lead.item.id ? "Opening…" : lead.action}
            </Button>
            {@render menu(lead)}
          </div>
          <div class="progress-stack">{@render meters(lead)}</div>
        </div>
      </div>
    </div>
  {/key}
  <div class="companions">
    {#each cards.slice(1) as card (card.item.id)}
      <div class="companion-row" style={entityPaper(card.item.kind).style}>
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
        <div class="corner">{@render menu(card, true)}</div>
      </div>
    {/each}
    {@render shortcuts()}
  </div>
  {#if error}<p role="alert" class="px-5 text-sm text-error-text">{error}</p>{/if}
</section>

<style>
  .activity { container-type: inline-size; margin: calc(-1 * (var(--prismedia-canvas-header-height, 0px) + var(--spacing-gutter))) calc(0.75rem - var(--spacing-gutter)) 0; }

  .feature {
    --cut-at: 100%;
    position: relative;
    isolation: isolate;
    background: var(--paper-grain) 0 0 / 256px var(--entity-deep);
    box-shadow: var(--shadow-panel);
    overflow: hidden;
  }

  .title-sheet { position: relative; isolation: isolate; padding: 1.25rem var(--home-inset) 1.5rem; }
  .title-sheet > :global(.paper-cut) { z-index: -1; }
  .feature:not(.cinema) { --cut-at: calc(100% - 9rem); }
  .feature:not(.cinema) .title-sheet { padding-top: calc(var(--prismedia-canvas-header-height, 0px) + 1.5rem); }

  .backdrop { display: block; width: 100%; height: clamp(13rem, 54cqi, 24rem); object-fit: cover; object-position: 50% 30%; animation: fade-in var(--duration-normal) linear; }
  .cinema::before { content: ""; position: absolute; inset: 0 0 auto; height: 7rem; background: linear-gradient(rgb(0 0 0 / 0.55), transparent); }
  .cinema .title-sheet { --cut-at: calc(100% - 5.5rem); box-shadow: 0 -3px 6px rgb(0 0 0 / 0.3), 0 -10px 24px rgb(0 0 0 / 0.26); background: var(--paper-grain) 0 0 / 256px var(--entity-mid); }

  .focus-copy { min-width: 0; }
  h1 { font-size: clamp(2rem, 4.6cqi, 3.5rem); overflow-wrap: anywhere; }
  .facts { display: flex; flex-wrap: wrap; align-items: center; gap: 0.3rem 1rem; margin-top: 0.75rem; font-weight: 500; color: var(--color-text-secondary); font-size: 1rem; overflow-wrap: anywhere; }
  .actions { display: flex; gap: var(--spacing-detail-gap); align-items: center; margin-top: 1.25rem; }
  .actions :global(.resume-primary) { min-width: 0; height: auto; min-height: var(--spacing-detail-action); padding-block: 0.5rem; padding-inline: 1.25rem; font-size: 1rem; white-space: normal; }
  .progress-stack { max-width: 24rem; }
  .progress-stack:not(:empty) { margin-top: 1.25rem; }

  .portrait { display: block; width: 8.5rem; margin-bottom: 1.25rem; }
  .art { position: relative; display: block; width: 3.5rem; height: 5rem; flex: none; overflow: hidden; border-radius: var(--radius-sm); }
  .art.large { width: 100%; height: auto; border-radius: var(--radius-lg); box-shadow: var(--shadow-elevated); }
  .art.large.unavailable { aspect-ratio: 2/3; }
  .art img { display: block; width: 100%; height: 100%; object-fit: cover; }
  .large img { height: auto; }

  .meter { display: flex; align-items: center; gap: 0.75rem; color: var(--color-text-secondary); font-size: var(--text-label); font-weight: 500; }
  .meter :global([data-slot="progress"]) { flex: 1; min-width: 0; height: 4px; background: rgb(20 20 22 / 0.62); }
  .meter :global([data-slot="progress-indicator"]) { background: var(--entity-accent); }
  .meter + .meter, .context .meter { margin-top: 0.375rem; }

  .companions { display: grid; gap: 1rem; min-width: 0; padding: 1.5rem var(--home-inset) 0; }
  .companion-row {
    position: relative;
    display: flex;
    align-items: center;
    min-width: 0;
    padding: 0.5rem;
    border-radius: var(--radius-lg);
    background: var(--paper-grain) 0 0 / 256px var(--color-surface-1);
    box-shadow: var(--shadow-panel);
    transition: transform var(--duration-normal) var(--ease-enter), box-shadow var(--duration-normal) var(--ease-default), background-color var(--duration-fast);
  }
  .companion-row:hover { transform: translateY(-3px); background-color: var(--color-surface-2); box-shadow: var(--shadow-elevated); }
  .companions :global(.companion) { flex: 1; min-width: 0; height: auto; padding: 0; gap: 0.75rem; justify-content: start; text-align: left; white-space: normal; background: none; }
  .corner { position: absolute; top: 0.375rem; right: 0.375rem; }
  .context { display: block; min-width: 0; flex: 1; overflow-wrap: anywhere; }
  .context strong { display: block; padding-right: 1.5rem; color: var(--color-text-primary); font: 600 1rem/1.25 var(--font-heading); letter-spacing: -0.015em; }
  .summary { display: block; margin-top: 0.2rem; color: var(--color-text-secondary); font-weight: 500; font-size: var(--text-control); line-height: 1.4; }
  .summary span + span::before { content: " · "; }

  @container (min-width: 40rem) {
    .companions { grid-template-columns: repeat(auto-fit, minmax(17rem, 1fr)); }
    .companions :global(nav) { grid-column: 1/-1; }
    .feature:not(.cinema) { --cut-at: calc(100% - 11rem); }
    .feature:not(.cinema) .title-sheet { display: flex; align-items: flex-end; gap: 2rem; padding-bottom: 2.25rem; }
    .feature:not(.cinema) .focus-copy { flex: 1; padding-right: 5rem; }
    .portrait { width: clamp(11rem, 18cqi, 15rem); flex: none; margin: 0; }
  }

  /* The picture is always shown whole; with room, the name and what to press share one row under it. */
  @container (min-width: 50rem) {
    .feature:not(.cinema) { --cut-at: calc(100% - 21rem); }
    .feature:not(.cinema) .focus-copy { max-width: calc(100% - 21rem); padding-right: 0; }
    .backdrop { height: clamp(22rem, 36cqi, 32rem); }
    .cinema .title-sheet { --cut-at: calc(100% - 16rem); padding-block: 1.5rem; }
    .cinema .focus-copy { display: grid; grid-template-columns: minmax(0, 1fr) 16rem; align-items: center; gap: 0 2.5rem; padding-right: 17rem; }
    .cinema .focus-copy > * { grid-column: 1; }
    .cinema .focus-copy > :is(.actions, .progress-stack) { grid-column: 2; margin-top: 0; }
    .cinema .focus-copy > .actions { grid-row: 1; }
    .cinema .focus-copy > .progress-stack { grid-row: 2; margin-top: 0.75rem; }
  }
</style>
