<script lang="ts">
  import type { EntityCardFull, EntityThumbnail } from "$lib/api/entities";
  import { getCapability } from "$lib/api/capabilities";
  import { CAPABILITY_KIND, PROGRESS_UNIT } from "$lib/api/generated/codes";
  import { updateEntityProgress } from "$lib/api/consumption";
  import { episodeDestination, episodeLabel } from "$lib/entities/episode-playback";
  import { playEpisode } from "$lib/entities/play-episode";
  import { videoContainerProgressDisplay } from "$lib/entities/video-container-progress";
  import MediaProgressPanel from "../MediaProgressPanel.svelte";

  let { owner, episodes, seasonNumber, homeId, refresh }: {
    owner: EntityCardFull;
    episodes: EntityThumbnail[];
    seasonNumber: (episode: EntityThumbnail) => number | null;
    homeId: string | null;
    refresh: () => Promise<void>;
  } = $props();
  let busy = $state(false);
  let launched = false;
  const progress = $derived(getCapability(owner.capabilities, CAPABILITY_KIND.progress));
  const display = $derived(videoContainerProgressDisplay(progress, null));
  const destination = $derived(episodeDestination(episodes, progress));

  $effect(() => {
    if (!launched && homeId === owner.id && destination) {
      launched = true;
      void playEpisode(destination.target.id, destination.replay, true);
    }
  });

  async function startOver() {
    if (!display || !destination || busy) return;
    const firstId = destination.first.id;
    busy = true;
    try {
      await updateEntityProgress(owner.id, {
        currentEntityId: firstId, unit: PROGRESS_UNIT.item,
        index: 0, total: display.total, reset: true,
      });
      await playEpisode(firstId, true);
    } finally {
      busy = false;
    }
  }

  async function setWatched(watched: boolean) {
    if (!display || busy) return;
    busy = true;
    try {
      await updateEntityProgress(owner.id, {
        currentEntityId: display.episodeId, unit: PROGRESS_UNIT.item,
        index: display.index, total: display.total, completed: watched,
      });
      await refresh();
    } finally {
      busy = false;
    }
  }
</script>

{#if destination}
  {@const action = destination}
  <MediaProgressPanel
    inline kind="watch" completed={display?.completed ?? false}
    percent={display?.percent ?? 0}
    positionLabel={episodeLabel(action.target, seasonNumber(action.target), action.seconds)}
    countLabel={display?.episodeLabel}
    canResume resumeLabel={action.label}
    canStartOver={Boolean(display && !action.replay && (action.seconds > 0 || action.first.id !== action.target.id))}
    {busy}
    onToggleCompleted={display ? setWatched : undefined}
    onResume={() => void playEpisode(action.target.id, action.replay)}
    onStartOver={startOver}
  />
{/if}
