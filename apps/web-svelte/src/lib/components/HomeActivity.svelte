<script lang="ts">
  import ContinueMenu from "$lib/components/stats/ContinueMenu.svelte";
  import { resolve } from "$app/paths";
  import { BookOpen, Headphones, Info, Play } from "@lucide/svelte";
  import { Button, Progress } from "@prismedia/ui-svelte";
  import { paletteFromImage } from "$lib/entities/artwork-palette";
  import { activityContext, describeActivity, type HomeActivity } from "$lib/entities/home-activity";
  import { resumeFromHome } from "$lib/entities/home-resume";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";

  let { entries, hideNsfw, onChange }: { entries: HomeActivity[]; hideNsfw: boolean; onChange: () => void } = $props();
  type Activity = ReturnType<typeof describeActivity>;
  let context = $state.raw<Awaited<ReturnType<typeof activityContext>>>();
  let artworkColor = $state<string>();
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
  {@const src = large ? card.item.coverUrl || card.item.coverThumbUrl : card.item.coverThumbUrl || card.item.coverUrl}
  {@const Icon = entityKindIcon(card.item.kind)}
  <span class="art" class:large>
    {#if src}
      <img src={src} alt="" decoding="async" fetchpriority={large ? "high" : "auto"}
        onload={event => {
          if (large && event.currentTarget instanceof HTMLImageElement) artworkColor = paletteFromImage(event.currentTarget)?.background;
        }} />
    {:else}
      <Icon class="size-1/2 text-text-muted" />
    {/if}
  </span>
{/snippet}

{#snippet meters(card: Activity)}
  {#if card.percent > 0}
    {#if card.secondary}<span class="reading-label">Reading · {card.percent}%</span>
    {:else if card.position && !card.position.includes("%")}
      <span class="reading-label">{card.percent}%</span>
    {/if}
    <Progress class="bg-white/20" value={card.percent} aria-label={card.reading ? "Reading progress" : "Playback progress"} />
  {/if}
  {#if card.secondary}
    <span class="reading-label">Listening · {card.secondary}%</span>
    <Progress class="bg-white/20" value={card.secondary} aria-label="Listening progress" />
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
      <p class="eyebrow">{lead.eyebrow}</p>
      <h1><a href={resolve(lead.href as "/")}>{lead.title}</a></h1>
      {#if lead.subtitle}<p class="byline">{lead.subtitle}</p>{/if}
      {#if lead.position}<p class="position">{lead.position}</p>{/if}
      <div class="progress-stack">{@render meters(lead)}</div>
      <div class="actions">
        <Button variant="primary" size="lg" class="resume-primary min-h-11 px-5 text-base font-semibold" disabled={!!opening} onclick={() => resume(lead)}>
          {#if lead.detailsOnly}<Info class="size-5" />{:else if lead.reading}<BookOpen class="size-5" />{:else if lead.listening}<Headphones class="size-5" />{:else}<Play class="size-5" />{/if}
          {opening === lead.item.id ? "Opening…" : lead.action}
        </Button>
        {@render menu(lead)}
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
                  {#if card.subtitle}<span class:by-author={card.bookByline}>{card.subtitle}</span>{/if}
                  {#if card.position}<span class="checkpoint">{card.position}</span>{/if}
                </span>
                {@render meters(card)}
              </span>
            </Button>
            {@render menu(card)}
          </div>
        {/each}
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
    padding: 2rem 1.25rem 0;
    background: radial-gradient(ellipse at 14% 30%, var(--wash), transparent 53%);
  }
  .cinema { display: flex; flex-direction: column; align-items: stretch; background: none; padding-top: 0; }
  .backdrop, .cinema::before { position: absolute; inset: 0; width: 100%; height: clamp(21rem, 75cqi, 25rem); z-index: -2; object-fit: cover; }
  .cinema::before {
    content: ""; z-index: -1;
    background: linear-gradient(to top, #000 2%, #000c 30%, transparent 75%),
      linear-gradient(to right, #0005, transparent 90%);
  }
  .focus-copy { min-width: 0; }
  .cinema .focus-copy { padding-top: clamp(8rem, 28cqi, 11rem); }
  .portrait, .art { display: block; min-width: 0; }
  .art { width: 3.5rem; flex: none; height: 5rem; display: grid; place-items: center; }
  .art.large { width: 100%; height: auto; max-height: 25rem; }
  .art img { display: block; width: 100%; height: 100%; min-height: 0; object-fit: contain; border-radius: var(--radius-md); }
  .large img { height: auto; max-height: 25rem; }
  .eyebrow { color: #efefef; font-size: .68rem; font-weight: 600; letter-spacing: .18em; text-transform: uppercase; }
  h1 { font: 700 clamp(1.6rem, 5.2cqi, 4rem)/1.06 var(--font-heading); letter-spacing: -.035em; margin: .55rem 0; text-wrap: balance; overflow-wrap: anywhere; }
  .cinema h1 { font-size: clamp(2.6rem, 5.2cqi, 4rem); }
  .byline, .position { color: #d2d3d6; font-size: clamp(.94rem, 1.65cqi, 1.35rem); }
  .position { margin-top: .4rem; }
  .cinema .byline, .cinema .position { display: inline; }
  .cinema .byline + .position::before { content: " · "; }
  .progress-stack { max-width: 24rem; margin-top: 1rem; }
  .companion-row { display: flex; align-items: center; gap: .25rem; min-width: 0; flex: 1; }
  .progress-stack, .context { --progress-fill: var(--color-text-primary); }
  .reading-label { display: block; color: var(--color-text-secondary); font: .75rem var(--font-mono); margin: .35rem 0; }
  .actions { display: flex; gap: .5rem; align-items: center; margin-top: 1.45rem; }
  .companions { display: flex; flex-direction: column; gap: 1rem; grid-column: 1/-1; min-width: 0; }
  .companions :global(.companion) { height: auto; padding: 0; gap: .9rem; justify-content: start; text-align: left; white-space: normal; min-width: 0; flex: 1; }
  .context { display: block; min-width: 0; flex: 1; }
  .context strong { font: 600 clamp(1rem, 1.45cqi, 1.2rem)/1.25 var(--font-heading); text-wrap: balance; overflow-wrap: anywhere; }
  .summary { display: block; overflow-wrap: anywhere; font-weight: 400; font-size: .94rem; line-height: 1.35; color: #c8c8cb; margin-top: .18rem; }
  .summary span + span::before { content: " · "; }
  .context :global([data-slot="progress"]) { margin-top: .35rem; }
  @container (max-width: 27rem) {
    .feature:not(.cinema) .actions :global(.resume-primary) { padding-inline: .6rem; font-size: .9rem; }
    .actions { gap: .2rem; }
    .cinema .progress-stack { width: 74%; }
  }
  @container (max-width: 22rem) {
    .feature:not(.cinema) .actions :global(.resume-primary svg) { display: none; }
  }
  @container (min-width: 40rem) {
    .feature { padding: 2.5rem 2rem 0; column-gap: 2rem; }
    .companions { flex-direction: row; gap: 2rem; }
    .portrait { max-width: 17rem; }
    .art.large img { max-height: 21rem; }
    .cinema .focus-copy { padding-top: 7rem; }
  }
  @container (min-width: 54rem) {
    .feature { grid-template-columns: 22% minmax(0,1fr) 31%; min-height: clamp(24rem, 38cqi, 32rem); padding: 2.75rem 2rem 1.75rem; column-gap: 3cqi; }
    .feature.solo { grid-template-columns: 24% minmax(0,1fr); }
    .art { width: clamp(4rem, 7cqi, 6rem); height: clamp(6rem, 10cqi, 9rem); }
    .art.large img { max-height: 25rem; }
    .companions { flex-direction: column; grid-column: auto; gap: 1.75rem; }
    .cinema { flex-direction: row; align-items: flex-end; justify-content: space-between; }
    .cinema .focus-copy { flex: 1; }
    .cinema .companions { width: 36%; gap: .75rem; }
    .cinema .summary { text-wrap: pretty; }
    .cinema .summary .checkpoint { display: block; }
    .cinema .summary .checkpoint::before { content: none; }
    .cinema .summary .by-author { display: none; }
    .cinema .actions :global(.resume-primary) { min-width: 9.75rem; min-height: 2.85rem; }
    .cinema .art { width: clamp(3.8rem, 6cqi, 5rem); height: clamp(5.7rem, 9cqi, 7.5rem); }
    .backdrop, .cinema::before { height: 100%; }
    .cinema::before { background: linear-gradient(to right,#000 0%,#0009 24%,transparent 65%),linear-gradient(to top,#000 0%,#000c 18%,transparent 54%),linear-gradient(#000,transparent 14%); }
  }
  @container (min-width: 66rem) {
    .cinema .companions { flex-direction: row; width: 47%; gap: 1.25rem; }
  }
</style>
