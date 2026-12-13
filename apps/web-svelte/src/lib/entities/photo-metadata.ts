import { getCapability } from "$lib/api/capabilities";
import type { EntityCapability, EntityCapabilityPhotoMetadataCapability } from "$lib/api/generated/model";
import { CAPABILITY_KIND, PHOTO_DATE_SOURCE } from "$lib/api/generated/codes";
import { numberValue } from "$lib/utils/format";
import type { EntityDetailTechnicalRow } from "./entity-detail";

const MINUTES_PER_HOUR = 60;
/** Cameras show shutter times this long or longer in seconds rather than as a fraction. */
const LONGEST_FRACTIONAL_EXPOSURE_SECONDS = 0.3;

/** Rows describing when, where, and how a photo was taken, leaving out anything the file does not hold. */
export function resolvePhotoRows(capabilities: EntityCapability[]): EntityDetailTechnicalRow[] {
  const photo = getCapability(capabilities, CAPABILITY_KIND.photoMetadata);
  if (!photo) return [];
  return [
    { label: photo.dateSource === PHOTO_DATE_SOURCE.fileModified ? "File date" : "Taken", value: formatTaken(photo) },
    { label: "Camera", value: formatCamera(photo) },
    { label: "Lens", value: photo.lensModel },
    { label: "Exposure", value: formatExposure(photo) },
    { label: "Focal length", value: formatFocalLength(photo) },
    { label: "Place", value: photo.placeName },
    { label: "Location", value: formatLocation(photo) },
  ].filter((row): row is EntityDetailTechnicalRow => Boolean(row.value));
}

/** When, where, and with what a photo was taken, for a single line. Missing facts are null. */
export function describePhoto(capabilities: EntityCapability[]): {
  taken: string | null;
  isFileDate: boolean;
  camera: string | null;
  location: string | null;
} {
  const photo = getCapability(capabilities, CAPABILITY_KIND.photoMetadata);
  return {
    taken: photo ? formatTaken(photo) : null,
    isFileDate: photo?.dateSource === PHOTO_DATE_SOURCE.fileModified,
    camera: photo ? formatCamera(photo) : null,
    location: photo ? photo.placeName ?? formatLocation(photo) : null,
  };
}

function formatTaken({ takenAt, utcOffsetMinutes }: EntityCapabilityPhotoMetadataCapability): string | null {
  if (!takenAt) return null;
  // The time already reads as it did where the photo was taken, so the viewer's own zone must not shift it.
  const local = new Date(`${takenAt}Z`);
  if (Number.isNaN(local.getTime())) return null;
  const time = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short", timeZone: "UTC" }).format(local);
  const offset = numberValue(utcOffsetMinutes);
  return offset === null ? time : `${time} ${formatOffset(offset)}`;
}

function formatOffset(minutes: number): string {
  if (minutes === 0) return "GMT";
  const size = Math.abs(minutes);
  const rest = size % MINUTES_PER_HOUR;
  const hours = Math.floor(size / MINUTES_PER_HOUR);
  return `GMT${minutes < 0 ? "−" : "+"}${hours}${rest ? `:${String(rest).padStart(2, "0")}` : ""}`;
}

/** Joins maker and model, which many cameras repeat: "NIKON CORPORATION" and "NIKON D90" read as "NIKON D90". */
function formatCamera({ cameraMake, cameraModel }: EntityCapabilityPhotoMetadataCapability): string | null {
  if (!cameraMake || !cameraModel) return cameraModel ?? cameraMake;
  const brand = cameraMake.split(/\s+/)[0].toLowerCase();
  return cameraModel.toLowerCase().startsWith(brand) ? cameraModel : `${cameraMake} ${cameraModel}`;
}

function formatExposure(photo: EntityCapabilityPhotoMetadataCapability): string | null {
  const aperture = numberValue(photo.aperture);
  const seconds = numberValue(photo.exposureSeconds);
  const iso = numberValue(photo.iso);
  return [
    aperture === null ? null : `ƒ/${rounded(aperture)}`,
    seconds === null ? null
      : seconds < LONGEST_FRACTIONAL_EXPOSURE_SECONDS ? `1/${Math.round(1 / seconds)} s` : `${rounded(seconds)} s`,
    iso === null ? null : `ISO ${iso}`,
  ].filter(Boolean).join(" · ") || null;
}

function formatFocalLength(photo: EntityCapabilityPhotoMetadataCapability): string | null {
  const actual = numberValue(photo.focalLengthMm);
  const equivalent = numberValue(photo.focalLength35Mm);
  if (actual === null) return equivalent === null ? null : `${rounded(equivalent)} mm equivalent`;
  return equivalent === null || rounded(equivalent) === rounded(actual)
    ? `${rounded(actual)} mm`
    : `${rounded(actual)} mm (${rounded(equivalent)} mm equivalent)`;
}

function formatLocation(photo: EntityCapabilityPhotoMetadataCapability): string | null {
  const latitude = numberValue(photo.latitude);
  const longitude = numberValue(photo.longitude);
  if (latitude === null || longitude === null) return null;
  return `${Math.abs(latitude).toFixed(5)}° ${latitude < 0 ? "S" : "N"}, ${Math.abs(longitude).toFixed(5)}° ${longitude < 0 ? "W" : "E"}`;
}

function rounded(value: number): string {
  return String(Math.round(value * 10) / 10);
}
