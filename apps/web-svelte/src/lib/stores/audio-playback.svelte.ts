import {
  MUSIC_PLAYER_MINI_SIDE,
  MUSIC_PLAYER_REPEAT_MODE,
  type ConsumptionModalityCode,
  type EntityKindCode,
  type MusicPlayerMiniSideCode,
  type MusicPlayerRepeatModeCode,
} from "$lib/api/generated/codes";
import type { AudioTrackListItemDto } from "$lib/entities/media-view-models";
import {
  audioChapterSpanAt,
  audioChapterSpans,
  audioEntryPosition,
  CHAPTER_RESTART_THRESHOLD_SECONDS,
  lastAudioChapterStart,
  type AudioChapterSpan,
} from "$lib/player/audio-chapters";
import { createOptionalContext } from "$lib/utils/context";

export type RepeatMode = MusicPlayerRepeatModeCode;
export type MiniPlayerSide = MusicPlayerMiniSideCode;

/** Where the queue was started from, used to label and link the now-playing artist/album. */
export interface PlaybackContext {
  albumId?: string | null;
  albumTitle?: string | null;
  artistId?: string | null;
  artistName?: string | null;
  /** Cover URL for the now-playing artwork when the track has none of its own. */
  coverUrl?: string | null;
  /** Album artwork by audio library id, used for mixed-album artist queues. */
  albumCoverUrls?: Record<string, string | null | undefined> | null;
  /** Aggregate that owns durable time-based progress for this concrete audio-track queue. */
  playbackOwnerEntityId?: string | null;
  playbackOwnerTitle?: string | null;
  playbackOwnerEntityKind?: EntityKindCode | null;
  /**
   * Modality the player reports for the owner. When set, every heartbeat posts the exact track
   * position and the server places the owner's progress cursor.
   */
  progressModality?: ConsumptionModalityCode | null;
  /** Capability-projected queue rule: source order is semantic and shuffle is unavailable. */
  preservesQueueOrder?: boolean | null;
  /** Capability-projected transport rule: variable-rate playback may be exposed. */
  supportsPlaybackRate?: boolean | null;
}

/** Element-level controls the global player registers so any component can drive playback. */
export interface PlaybackController {
  toggle: () => void;
  pauseForReading?: () => Promise<void>;
  seek: (seconds: number) => void;
  playTrack: (track: AudioTrackListItemDto) => void;
}

/** One entry the transport steps through: an embedded chapter of a file, or a whole file. */
export interface AudioQueueEntry {
  key: string;
  track: AudioTrackListItemDto;
  /** Index into the play order of the entry's file. */
  orderIndex: number;
  /** The chapter this entry plays, or null when the file plays whole. */
  chapter: AudioChapterSpan | null;
}

export interface PlayOptions {
  /** Select the exact row when a playlist includes a track directly and through an album. */
  startIndex?: number;
  shuffle?: boolean;
  /** Local timestamp within the selected concrete track. */
  startSeconds?: number;
}

function shuffleInPlace<T>(items: T[]): T[] {
  for (let i = items.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1));
    [items[i], items[j]] = [items[j], items[i]];
  }
  return items;
}

export const PRISMEDIA_AUDIO_ARTWORK_FALLBACK = "/brand/prismedia-artwork.png";
export const AUDIO_PLAYBACK_SAVE_EVENT = "prismedia:audio-playback-save";

export function resolveAudioArtwork(
  track: AudioTrackListItemDto | null | undefined,
  context: PlaybackContext | null | undefined,
): string {
  const albumCover = track?.libraryId ? context?.albumCoverUrls?.[track.libraryId] : null;
  return albumCover || context?.coverUrl || PRISMEDIA_AUDIO_ARTWORK_FALLBACK;
}

export interface ResolvedAudioArtist {
  name: string | null;
  artistId: string | null;
}

function normalizedArtistName(value: string | null | undefined): string | null {
  const normalized = value?.trim();
  return normalized ? normalized : null;
}

/** Resolve per-track artist metadata before the structural album/queue fallback. */
export function resolveAudioArtist(
  track: AudioTrackListItemDto | null | undefined,
  context: PlaybackContext | null | undefined,
): ResolvedAudioArtist {
  const trackArtist = normalizedArtistName(
    track?.embeddedArtist ?? track?.performers?.[0]?.name,
  );
  const contextArtist = normalizedArtistName(context?.artistName);
  const sharesContextArtist =
    trackArtist !== null &&
    contextArtist !== null &&
    trackArtist.localeCompare(contextArtist, undefined, { sensitivity: "accent" }) === 0;

  return {
    name: trackArtist ?? contextArtist,
    artistId: context?.artistId && (trackArtist === null || sharesContextArtist)
      ? context.artistId
      : null,
  };
}

/**
 * Shared, app-global audio playback queue. Holds the loaded tracks (`queue`), the play `order` over
 * them (a list of indices, sequential or shuffled), and the current `position` within that order, so
 * "up next" is always knowable. Shuffle builds a persistent shuffled order and `next()` walks it —
 * it never re-randomises on advance. The store does not own the <audio> element; the global player
 * registers a {@link PlaybackController} and pushes transport state (`playing`, `currentTime`,
 * `duration`) here so other surfaces (track rows, the queue flyout) can reflect and drive playback.
 */
export class AudioPlaybackStore {
  /** A settled audiobook write invalidates the matching book's cross-format targets. */
  savedCheckpoint = $state.raw<{ ownerId: string } | null>(null);

  /** Pause narration and let the server place the reading cursor before opening the reader. */
  async pauseForReading() {
    await this.#controller?.pauseForReading?.();
  }

  /** The reader supplies its own transport while the companion audiobook is visible. */
  companionOwnerId = $state<string | null>(null);

  /** Feedback for a queue edit made outside the player. */
  queueNotice = $state.raw<{ message: string } | null>(null);

  /** The loaded source tracks. */
  queue = $state.raw<AudioTrackListItemDto[]>([]);
  /** Indices into {@link queue} defining play order (sequential or shuffled). */
  order = $state.raw<number[]>([]);
  /** Index into {@link order} of the current track, or -1 when nothing is loaded. */
  position = $state(-1);
  shuffle = $state(false);
  repeat = $state<RepeatMode>(MUSIC_PLAYER_REPEAT_MODE.off);
  context = $state.raw<PlaybackContext | null>(null);
  volume = $state(1);
  muted = $state(false);
  collapsed = $state(false);
  collapsedSide = $state<MiniPlayerSide>(MUSIC_PLAYER_MINI_SIDE.left);

  // Transport state: playIntent is the user's/restored desired state; playing is
  // only the actual state mirrored from the global player's <audio> element.
  playIntent = $state(false);
  playing = $state(false);
  currentTime = $state(0);
  duration = $state(0);

  #controller: PlaybackController | null = null;

  /** The track currently playing, or null when the queue is empty. */
  readonly currentTrack = $derived(
    this.position >= 0 && this.position < this.order.length
      ? (this.queue[this.order[this.position]!] ?? null)
      : null,
  );

  /** Tracks queued after the current one, in play order. */
  readonly upNext = $derived(
    this.order.slice(this.position + 1).map((index) => this.queue[index]!).filter(Boolean),
  );

  /**
   * Whether each file's embedded chapters play as their own entries. Only queues whose source order
   * carries meaning (audiobooks) split their files; music plays every file whole.
   */
  readonly playsChapters = $derived(this.context?.preservesQueueOrder === true);

  /** Ordered narration must never inherit music edits or lose its progress owner. */
  readonly canEditQueue = $derived(!this.playsChapters && !this.context?.progressModality);

  /** Embedded chapter spans of the current file, measured against its loaded duration. */
  readonly currentChapters = $derived(
    this.playsChapters ? audioChapterSpans(this.currentTrack, this.duration) : [],
  );

  /** The chapter playing now, or null when the current file plays whole. */
  readonly currentChapter = $derived(audioChapterSpanAt(this.currentChapters, this.currentTime));

  /** The current file's chapter after the one playing, when there is one. */
  readonly nextChapter = $derived(
    this.currentChapter ? (this.currentChapters[this.currentChapter.index + 1] ?? null) : null,
  );

  /** The current file's chapter before the one playing, when there is one. */
  readonly previousChapter = $derived(
    this.currentChapter ? (this.currentChapters[this.currentChapter.index - 1] ?? null) : null,
  );

  /** Title of the entry playing: its chapter, else its file. */
  readonly entryTitle = $derived(this.currentChapter?.title ?? this.currentTrack?.title ?? null);

  /** Where the entry playing begins in its file, its length (0 while unknown), and the position inside it. */
  readonly #entry = $derived(audioEntryPosition(this.currentChapters, this.currentTime, this.duration));
  readonly entryStart = $derived(this.#entry.start);
  readonly entryDuration = $derived(this.#entry.duration);
  readonly entryTime = $derived(this.#entry.position);

  /** Entries queued after the one playing, in play order: the current file's later chapters first. */
  readonly upNextEntries = $derived.by(() => {
    const entries: AudioQueueEntry[] = [];
    const current = this.currentTrack;
    if (current && this.currentChapter) {
      for (const chapter of this.currentChapters.slice(this.currentChapter.index + 1)) {
        entries.push(queueEntry(current, this.position, chapter));
      }
    }
    for (let orderIndex = this.position + 1; orderIndex < this.order.length; orderIndex++) {
      const track = this.queue[this.order[orderIndex]!];
      if (!track) continue;
      const chapters = this.playsChapters ? audioChapterSpans(track) : [];
      if (chapters.length === 0) entries.push(queueEntry(track, orderIndex, null));
      for (const chapter of chapters) entries.push(queueEntry(track, orderIndex, chapter));
    }
    return entries;
  });

  readonly hasNext = $derived(
    this.nextChapter !== null ||
      (this.position >= 0 &&
        (this.position < this.order.length - 1 ||
          (this.repeat === MUSIC_PLAYER_REPEAT_MODE.all && this.order.length > 0))),
  );
  readonly hasPrev = $derived(
    this.previousChapter !== null ||
      this.position > 0 ||
      (this.repeat === MUSIC_PLAYER_REPEAT_MODE.all && this.order.length > 1),
  );

  isCurrent(trackId: string): boolean {
    return this.currentTrack?.id === trackId;
  }

  /** Compare the source list, independent of the active shuffle order. */
  matchesQueue(tracks: readonly AudioTrackListItemDto[]): boolean {
    return this.queue.length === tracks.length &&
      (this.queue === tracks || tracks.every((track, index) => this.queue[index]?.id === track.id));
  }

  /** Where `track` begins when Previous steps back into it: its last chapter when it plays as chapters. */
  steppingBackStart(track: AudioTrackListItemDto | null | undefined): number {
    return this.playsChapters ? lastAudioChapterStart(track) : 0;
  }

  /**
   * Where Previous lands inside the current file from its position `fileSeconds`: the chapter
   * playing restarts once it has played past the restart threshold, otherwise the previous chapter
   * starts. Null when Previous leaves the file, or the file plays whole.
   */
  previousChapterStart(fileSeconds: number): number | null {
    const chapter = audioChapterSpanAt(this.currentChapters, fileSeconds);
    if (!chapter) return null;
    if (fileSeconds - chapter.startSeconds > CHAPTER_RESTART_THRESHOLD_SECONDS) return chapter.startSeconds;
    return this.currentChapters[chapter.index - 1]?.startSeconds ?? null;
  }

  /**
   * Repeat-one replays the chapter playing: once playback reaches `fileSeconds` at or past its end,
   * the chapter's start; otherwise null. Seeks move the store's position first, so only playback
   * itself runs past a chapter's end.
   */
  repeatedChapterStart(fileSeconds: number): number | null {
    const chapter = this.currentChapter;
    if (this.repeat !== MUSIC_PLAYER_REPEAT_MODE.one || chapter?.endSeconds == null) return null;
    return fileSeconds >= chapter.endSeconds ? chapter.startSeconds : null;
  }

  /**
   * Loads a track list and starts playback. With `shuffle`, builds a shuffled order (the start track,
   * when given, stays first); otherwise plays in list order starting at the given track.
   */
  play(
    tracks: AudioTrackListItemDto[],
    startTrackId?: string | null,
    context?: PlaybackContext | null,
    options?: PlayOptions,
  ) {
    if (tracks.length === 0) return;
    const previousTrack = this.currentTrack;
    this.queueNotice = null;
    this.queue = tracks;
    this.context = context ?? null;
    if (this.context?.preservesQueueOrder) this.shuffle = false;
    else if (options?.shuffle !== undefined) this.shuffle = options.shuffle;
    this.playIntent = true;

    const startIndex = options?.startIndex !== undefined && tracks[options.startIndex]?.id === startTrackId
      ? options.startIndex
      : startTrackId ? tracks.findIndex((track) => track.id === startTrackId) : -1;
    if (this.shuffle) {
      const indices = tracks.map((_, index) => index);
      if (startIndex >= 0) {
        const rest = shuffleInPlace(indices.filter((index) => index !== startIndex));
        this.order = [startIndex, ...rest];
      } else {
        this.order = shuffleInPlace(indices);
      }
      this.position = 0;
    } else {
      this.order = tracks.map((_, index) => index);
      this.position = startIndex >= 0 ? startIndex : 0;
    }

    const currentQueueIndex = this.order[this.position] ?? -1;
    const currentTrack = this.queue[currentQueueIndex];
    // Shuffling from the playing song replaces its queue, not its audio element.
    // The element keeps its time and does not emit another playing event.
    const sameSource = previousTrack != null && previousTrack.id === currentTrack?.id;
    if (!sameSource) this.playing = false;
    const requestedStart = Number(options?.startSeconds ?? (sameSource ? this.currentTime : 0));
    const maxDuration = currentTrack?.duration ?? Number.POSITIVE_INFINITY;
    this.currentTime = Number.isFinite(requestedStart)
      ? Math.max(0, Math.min(requestedStart, maxDuration || Number.POSITIVE_INFINITY))
      : 0;
    this.duration = currentTrack?.duration ?? 0;
    if (!currentTrack) return;
    this.#controller?.playTrack(currentTrack);
    // An explicit start is a destination. A track that is already loaded keeps its element time
    // unless the player is told to move, so seek there too.
    if (options?.startSeconds !== undefined) this.#controller?.seek(this.currentTime);
  }

  /**
   * Insert music immediately after the current occurrence or at the tail. Queue edits never call
   * the transport. With no active queue, the first addition is ready to play, initially paused.
   */
  enqueue(tracks: AudioTrackListItemDto[], next: boolean, context?: PlaybackContext | null): void {
    if (!this.canEditQueue || context?.preservesQueueOrder || context?.progressModality) return;
    const additions = tracks.filter((track) => !track.isWanted && track.hasSourceMedia !== false);
    if (!additions.length) return;

    // A mixed queue must not inherit one album's artwork, title or artist for unrelated songs.
    const covers = { ...this.context?.albumCoverUrls };
    const materialize = (track: AudioTrackListItemDto, source?: PlaybackContext | null) => {
      const id = track.libraryId;
      if (id) {
        const artwork = source?.albumCoverUrls?.[id] || source?.coverUrl;
        if (artwork) covers[id] = artwork;
      }
      if (!source?.artistName && !source?.albumTitle) return track;
      return {
        ...track,
        embeddedArtist: resolveAudioArtist(track, source).name,
        embeddedAlbum: track.embeddedAlbum ?? source.albumTitle ?? null,
      };
    };
    const queue = this.queue.map((track) => materialize(track, this.context));
    const sourceIndex = next ? (this.order[this.position] ?? -1) + 1 : queue.length;
    const inserts = additions.map((track) => materialize(track, context));
    this.queue = [...queue.slice(0, sourceIndex), ...inserts, ...queue.slice(sourceIndex)];
    const remapped = this.order.map((index) => index >= sourceIndex ? index + inserts.length : index);
    const target = next ? this.position + 1 : remapped.length;
    this.order = [
      ...remapped.slice(0, target),
      ...inserts.map((_, index) => sourceIndex + index),
      ...remapped.slice(target),
    ];
    this.context = { albumCoverUrls: covers };
    if (this.position < 0) {
      this.position = 0;
      this.duration = inserts[0]?.duration ?? 0;
      this.collapsed = false;
    }
    const label = additions.length === 1 ? additions[0]!.title : `${additions.length} tracks`;
    this.queueNotice = { message: next && queue.length ? `Playing next · ${label}` : `Added to queue · ${label}` };
  }

  /** Reorder one upcoming occurrence without changing the song, history or shuffle setting. */
  moveUpcoming(from: number, to: number): void {
    if (!this.canEditQueue || from === to ||
        ![from, to].every((index) => Number.isInteger(index) && index > this.position && index < this.order.length)) return;
    const order = this.order.slice();
    order.splice(to, 0, ...order.splice(from, 1));
    if (this.shuffle) this.order = order;
    else {
      this.queue = order.map((index) => this.queue[index]!);
      this.order = order.map((_, index) => index);
    }
  }

  /** Remove by play-order position, even when another copy of this song is playing. */
  removeUpcoming(index: number): void {
    if (!Number.isInteger(index) || index <= this.position || index >= this.order.length) return;
    this.#removeUpcoming(index, 1);
  }

  /** Clear only upcoming entries, retaining the current track and earlier queue. */
  clearUpcoming(): void {
    this.#removeUpcoming(this.position + 1, this.order.length - this.position - 1);
  }

  #removeUpcoming(start: number, count: number): void {
    if (!this.canEditQueue || count < 1) return;
    const removed = new Set(this.order.slice(start, start + count));
    const remap = new Map<number, number>();
    this.queue = this.queue.filter((_, index) => {
      if (removed.has(index)) return false;
      remap.set(index, remap.size);
      return true;
    });
    this.order = this.order.filter((index) => !removed.has(index)).map((index) => remap.get(index)!);
  }

  /**
   * Toggles shuffle, building the list rather than randomising on advance. Turning it on keeps the
   * already-played history and current track and shuffles only the upcoming entries; turning it off
   * restores list order and keeps the current track playing.
   */
  toggleShuffle() {
    if (this.context?.preservesQueueOrder) return;
    if (this.order.length === 0) {
      this.shuffle = !this.shuffle;
      return;
    }

    const currentQueueIndex = this.order[this.position]!;
    if (!this.shuffle) {
      const upcoming = shuffleInPlace(this.order.slice(this.position + 1));
      this.order = [...this.order.slice(0, this.position + 1), ...upcoming];
      this.shuffle = true;
    } else {
      this.order = this.queue.map((_, index) => index);
      this.position = this.order.indexOf(currentQueueIndex);
      this.shuffle = false;
    }
  }

  cycleRepeat() {
    this.repeat =
      this.repeat === MUSIC_PLAYER_REPEAT_MODE.off
        ? MUSIC_PLAYER_REPEAT_MODE.all
        : this.repeat === MUSIC_PLAYER_REPEAT_MODE.all
          ? MUSIC_PLAYER_REPEAT_MODE.one
          : MUSIC_PLAYER_REPEAT_MODE.off;
  }

  /** Advances to the next track in order (wrapping when repeat-all). Returns false at the end. */
  next(): boolean {
    if (this.order.length === 0) return false;
    if (this.position < this.order.length - 1) {
      this.position++;
      return true;
    }
    if (this.repeat === MUSIC_PLAYER_REPEAT_MODE.all) {
      this.position = 0;
      return true;
    }
    return false;
  }

  /** Steps back one track in order (wrapping when repeat-all). Returns false at the start. */
  prev(): boolean {
    if (this.position > 0) {
      this.position--;
      return true;
    }
    if (this.repeat === MUSIC_PLAYER_REPEAT_MODE.all && this.order.length > 0) {
      this.position = this.order.length - 1;
      return true;
    }
    return false;
  }

  /** Jumps to a specific spot in the play order (e.g. clicking an up-next item). */
  jumpTo(orderIndex: number) {
    if (orderIndex >= 0 && orderIndex < this.order.length) {
      this.position = orderIndex;
    }
  }

  /** Fully clears playback: empties the queue, resets transport, and drops shuffle/repeat. */
  clear() {
    this.queueNotice = null;
    this.queue = [];
    this.order = [];
    this.position = -1;
    this.context = null;
    this.playIntent = false;
    this.playing = false;
    this.currentTime = 0;
    this.duration = 0;
    this.shuffle = false;
    this.repeat = MUSIC_PLAYER_REPEAT_MODE.off;
    this.collapsed = false;
  }

  /** Restores a persisted queue and player settings after page load. */
  restore(state: {
    queue: AudioTrackListItemDto[];
    order: number[];
    position: number;
    currentTime: number;
    playing: boolean;
    shuffle: boolean;
    repeat: RepeatMode;
    context?: PlaybackContext | null;
    volume: number;
    muted: boolean;
    collapsed: boolean;
    collapsedSide: MiniPlayerSide;
  }) {
    const queue = state.queue;
    const order = state.order.filter((index) => index >= 0 && index < queue.length);
    const restoredOrder = order.length === queue.length ? order : queue.map((_, index) => index);
    const restoredPosition = queue.length === 0
      ? -1
      : Math.max(0, Math.min(state.position, Math.max(0, restoredOrder.length - 1)));
    const currentQueueIndex = restoredOrder[restoredPosition] ?? -1;
    const preservesQueueOrder = state.context?.preservesQueueOrder === true;
    this.queue = queue;
    this.order = preservesQueueOrder ? queue.map((_, index) => index) : restoredOrder;
    this.position = preservesQueueOrder ? this.order.indexOf(currentQueueIndex) : restoredPosition;
    this.playIntent = state.playing && queue.length > 0;
    this.playing = false;
    this.shuffle = preservesQueueOrder ? false : state.shuffle;
    this.repeat = state.repeat;
    this.context = state.context ?? null;
    this.duration = queue[this.order[this.position] ?? -1]?.duration ?? 0;
    this.currentTime = Math.max(0, Math.min(state.currentTime, this.duration || Number.POSITIVE_INFINITY));
    this.volume = Math.max(0, Math.min(1, state.volume));
    this.muted = state.muted;
    this.collapsed = state.collapsed;
    this.collapsedSide = state.collapsedSide;
  }

  /** The global player registers element control here; returns a detach function. */
  attachController(controller: PlaybackController): () => void {
    this.#controller = controller;
    return () => {
      if (this.#controller === controller) this.#controller = null;
    };
  }

  /** Toggles play/pause on the live <audio> element via the registered controller. */
  toggle() {
    this.#controller?.toggle();
  }

  seek(seconds: number) {
    this.#controller?.seek(seconds);
  }
}

function queueEntry(
  track: AudioTrackListItemDto,
  orderIndex: number,
  chapter: AudioChapterSpan | null,
): AudioQueueEntry {
  return { key: `${orderIndex}:${chapter?.markerId ?? "whole"}`, track, orderIndex, chapter };
}

const ctx = createOptionalContext<AudioPlaybackStore | null>("AudioPlayback", null);

export function provideAudioPlayback(): AudioPlaybackStore {
  return ctx.provide(new AudioPlaybackStore())!;
}

/** Returns the playback store, or null when used outside the provider (e.g. in isolation). */
export const useAudioPlayback = ctx.use;
