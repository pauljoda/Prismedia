import { updateEntityProgress } from "$lib/api/consumption";
import { CONSUMPTION_MODALITY } from "$lib/api/generated/codes";

/** Serialize seeks, pauses and part transitions so an older write cannot replace the last one. */
export class ListeningCheckpoint {
  settled = Promise.resolve();

  save(ownerId: string, trackId: string, positionSeconds: number, activitySeconds: number | null,
    completed: boolean, onSaved?: () => void) {
    this.settled = this.settled
      .then(() => updateEntityProgress(ownerId, {
        modality: CONSUMPTION_MODALITY.listening,
        listening: { trackEntityId: trackId, markerId: null, offsetSeconds: Math.max(0, positionSeconds) },
        completed: completed ? true : null,
        activitySeconds,
      }))
      .then(() => onSaved?.())
      .catch(() => undefined);
  }
}
