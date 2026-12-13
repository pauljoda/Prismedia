import type { PhotoGroupMember } from "$lib/api/photo-review";
import { formatBytes } from "$lib/utils/format";

/** One fact that helps to choose between photos of a group. */
export interface PhotoGroupFact {
  label: string;
  value: string;
  /** Whether no photo of the group does better while another does worse. */
  best: boolean;
}

const UNKNOWN = "—";

/** What sets shots of one scene apart. */
export function shotFacts(member: PhotoGroupMember, members: PhotoGroupMember[]): PhotoGroupFact[] {
  const rating = (candidate: PhotoGroupMember) => Number(candidate.photo.rating ?? 0);
  return [
    { label: "Sharpness", value: member.sharpness?.toString() ?? UNKNOWN, best: isBest(member, members, (one) => one.sharpness ?? 0) },
    { label: "Time", value: member.takenAt?.slice(11, 19) ?? UNKNOWN, best: false },
    { label: "Size", value: formatBytes(member.sizeBytes), best: false },
    { label: "Rating", value: rating(member) > 0 ? String(rating(member)) : UNKNOWN, best: isBest(member, members, rating) },
  ];
}

/** What sets copies of one photo apart. */
export function copyFacts(member: PhotoGroupMember, members: PhotoGroupMember[]): PhotoGroupFact[] {
  const pixels = ({ width, height }: PhotoGroupMember) => (width ?? 0) * (height ?? 0);
  return [
    { label: "Dimensions", value: member.width && member.height ? `${member.width} × ${member.height}` : UNKNOWN, best: isBest(member, members, pixels) },
    { label: "Size", value: formatBytes(member.sizeBytes), best: isBest(member, members, (one) => one.sizeBytes) },
    { label: "Date", value: member.takenAt?.slice(0, 10) ?? UNKNOWN, best: isBest(member, members, (one) => Number(one.takenAt !== null)) },
    { label: "Place", value: member.hasPlace ? "Yes" : UNKNOWN, best: isBest(member, members, (one) => Number(one.hasPlace)) },
    { label: "Tags", value: String(member.tagCount), best: isBest(member, members, (one) => one.tagCount) },
    { label: "Folder", value: member.folder ?? UNKNOWN, best: false },
  ];
}

/** Heading for shots of one scene, such as "3 shots in 4 seconds". */
export function describeShots(members: PhotoGroupMember[]): string {
  const times = members.flatMap(({ takenAt }) => (takenAt ? [Date.parse(`${takenAt}Z`)] : []));
  const seconds = Math.round((Math.max(...times) - Math.min(...times)) / 1000);
  if (!(seconds > 0)) return `${members.length} shots in the same second`;
  return `${members.length} shots in ${seconds} ${seconds === 1 ? "second" : "seconds"}`;
}

function isBest(member: PhotoGroupMember, members: PhotoGroupMember[], score: (member: PhotoGroupMember) => number): boolean {
  const scores = members.map(score);
  const top = Math.max(...scores);
  return score(member) === top && scores.some((value) => value < top);
}
