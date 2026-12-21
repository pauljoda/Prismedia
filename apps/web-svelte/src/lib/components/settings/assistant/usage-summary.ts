import { ASSISTANT_WORK as Work } from "$lib/api/generated/codes";
import { ROLE_LABELS } from "./assistant-models";

const activities: Record<string, string> = {
  [Work.conversation]: "Chat",
  [Work.contentFinding]: "Find missing content",
  [Work.metadataCleanup]: "Metadata cleanup",
  [Work.seriesUpgrade]: "AI Upgrade",
  [Work.artworkReview]: "Vision · Artwork",
  [Work.frameIdentification]: "Vision · Identification",
  [Work.sceneCheck]: "Vision · Scene checks",
};

export function workLabel(work: string | null, role?: string) {
  return (work && activities[work]) || (role && ROLE_LABELS[role]) || "Automation";
}
