<script lang="ts">
  import { onMount } from "svelte";
  import { ArrowUpRight, BookOpen, Clapperboard, Clock3, FolderPlus, ListChecks, Play, Search, Shuffle, Subtitles, Telescope, Tv } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import { ENTITY_KIND } from "$lib/api/generated/codes";
  import type { AssistantContextEntity } from "$lib/assistant/assistant-context.svelte";

  let { entity, playing = false, path = "", onpick }: { playing?: boolean; path?: string; entity: AssistantContextEntity | null; onpick: (prompt: string) => void } = $props();

  const session = useSession();
  const decks = [
    [
      { icon: Subtitles, title: "Find a scene", prompt: "Find the episode where Pikachu gets sick. Show the lines and timestamps that match." },
      { icon: Clock3, title: "Pick up a show", prompt: "Which shows did I leave unfinished? Help me pick one to resume tonight." },
      { icon: FolderPlus, title: "Build a watchlist", prompt: "Pick three recent additions for a weekend marathon and draft a collection for me to review." },
    ],
    [
      { icon: Search, title: "Trace a quote", prompt: "Which movie has the line “Here’s looking at you, kid”? Take me to the scene." },
      { icon: Telescope, title: "Check a series", prompt: "Check the last series I watched for missing episodes. Flag anything already requested." },
      { icon: Clapperboard, title: "Movie night", prompt: "Find two unwatched movies under 100 minutes. Compare them without spoilers." },
    ],
    [
      { icon: Tv, title: "Catch up", prompt: "Look at my recent shows. Which have new episodes in my library that I haven’t watched?" },
      { icon: BookOpen, title: "Browse the shelves", prompt: "What books and comics have arrived lately? Group them by series." },
      { icon: ListChecks, title: "Review requests", prompt: "Check my requests and tell me which are still waiting and which are ready to watch." },
    ],
    [
      { icon: Play, title: "Choose a short break", prompt: "I have 30 minutes. What could I finish from my Continue Watching list?" },
      { icon: Subtitles, title: "Search dialogue", prompt: "Find scenes that mention a time machine. Show me a few lines around each match." },
      { icon: FolderPlus, title: "Organize favorites", prompt: "Find my favorite films from the 1990s and suggest a collection I can approve." },
    ],
  ];
  // Advance once per new empty chat. No timer moves a card out from under a reader.
  let index = $state(0);
  const storageKey = "prismedia-assistant-suggestions";
  function advance() {
    index = (index + 1) % decks.length;
    try { sessionStorage.setItem(storageKey, String(index)); } catch { /* Tab storage may be blocked. */ }
  }
  onMount(() => {
    try { index = Number(sessionStorage.getItem(storageKey) ?? -1); } catch { index = -1; }
    if (!Number.isInteger(index) || index >= decks.length || index < -1) index = -1;
    advance();
  });
  const cards = $derived.by(() => {
    const deck = decks[index];
    if (playing && entity) return [
      { icon: Subtitles, title: "What did I miss?", prompt: "Read the dialogue from the last minute up to my current position. Explain what just happened without spoiling anything ahead." },
      { icon: Play, title: "Replay a line", prompt: "Find the last few lines before this moment and show timestamps so I can play them again." },
      deck[2],
    ];
    if (entity?.kind === ENTITY_KIND.collection || path === "/collections") return [
      { icon: FolderPlus, title: "Round out a collection", prompt: entity ? "Find titles that fit this collection but aren’t in it yet. Explain why and let me review the additions." : "Check my collections for gaps. Suggest related titles I already own before looking for missing ones." },
      ...deck.slice(1),
    ];
    if (!entity) {
      if (path.startsWith("/downloads")) return [
        { icon: ListChecks, title: "Check the queue", prompt: "Check my downloads for failures or stalls. Explain what to try first and leave paused items alone." },
        { icon: Search, title: "Check for duplicates", prompt: "Compare active downloads with existing copies and recent imports. Flag possible duplicates for review." },
        deck[2],
      ];
      if (path.startsWith("/settings") && session.isAdmin) return [
        { icon: ListChecks, title: "Check my setup", prompt: "Check my server and worker status. Look for configuration issues and explain what needs attention before changing anything." },
        ...deck.slice(1),
      ];
      if (path === "/" && index % 2 === 0) return [
        { icon: Play, title: "Tonight’s picks", prompt: "Use my recent viewing and favorites to suggest something I can finish tonight. Include one title I’ve already started." },
        ...deck.slice(1),
      ];
      return deck;
    }
    if (entity.kind === ENTITY_KIND.videoEpisode || entity.kind === ENTITY_KIND.movie || entity.kind === ENTITY_KIND.video)
      return [{ icon: Subtitles, title: "Find a line", prompt: "Help me find a scene in this title. Ask what I remember, then look for matching dialogue and show playable timestamps." }, ...deck.slice(1)];
    const focus = entity.kind === ENTITY_KIND.videoSeries
      ? { icon: ListChecks, title: "Check this series", prompt: "Compare this series with the episode guide. Separate missing episodes from pending requests." }
      : { icon: Search, title: "Explore this title", prompt: "What else in my library is connected to this title? Tell me what they have in common." };
    if (entity.kind === ENTITY_KIND.videoSeries && session.isAdmin && session.ai?.upgradeReady && index % 2 === 1) {
      return [{ icon: Telescope, title: "Set up AI Upgrade", prompt: "Help me set up AI Upgrade for this series. Ask what I want improved, save my wording as the standing instructions and show me the plan before starting." }, ...deck.slice(1)];
    }
    return [focus, ...deck.slice(1)];
  });
</script>

<section class="relative w-full max-w-3xl" aria-label="Suggested prompts">
  <div class="mb-2 flex items-center justify-between">
    <h3 class="text-xs font-medium text-text-secondary">{entity ? "Start with this title" : "Try asking"}</h3>
    <Button variant="ghost" size="xs" class="gap-1.5 text-text-secondary" onclick={advance}>
      <Shuffle class="size-3.5" /> Shuffle
    </Button>
  </div>
  <div class="grid grid-cols-[repeat(auto-fit,minmax(min(100%,13rem),1fr))] gap-2" aria-live="polite">
    {#each cards as card, i (card.title)}
      <Button variant="outline" style="--assistant-hue: var(--color-material-spectrum-{['red', 'yellow', 'cyan'][i]})"
        class="assistant-suggestion group h-auto min-w-0 flex-col items-stretch justify-start gap-2 rounded-lg bg-surface-2/85 px-4 py-3 text-left whitespace-normal backdrop-blur-sm"
        onclick={() => onpick(card.prompt)}>
        <span class="flex items-center gap-2 font-heading text-sm font-semibold text-text-primary">
          <card.icon class="size-4 shrink-0 text-text-secondary" />{card.title}
          <ArrowUpRight class="ml-auto size-3.5 shrink-0 text-text-muted group-hover:text-text-primary" />
        </span>
        <span class="text-[0.8125rem] leading-5 font-normal whitespace-normal text-text-secondary [overflow-wrap:anywhere]">{card.prompt}</span>
      </Button>
    {/each}
  </div>
</section>
