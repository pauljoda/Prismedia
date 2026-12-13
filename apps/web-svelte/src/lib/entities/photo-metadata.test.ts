import { describe, expect, it } from "vitest";
import type { EntityCapability, EntityCapabilityPhotoMetadataCapability } from "$lib/api/generated/model";
import { CAPABILITY_KIND, PHOTO_DATE_SOURCE } from "$lib/api/generated/codes";
import { resolvePhotoRows } from "./photo-metadata";

const nothing: EntityCapabilityPhotoMetadataCapability = {
  kind: CAPABILITY_KIND.photoMetadata,
  takenAt: null, utcOffsetMinutes: null, dateSource: null,
  cameraMake: null, cameraModel: null, lensModel: null,
  aperture: null, exposureSeconds: null, iso: null, focalLengthMm: null, focalLength35Mm: null,
  latitude: null, longitude: null, altitudeMeters: null,
};

function rows(photo: Partial<EntityCapabilityPhotoMetadataCapability>): Record<string, string> {
  const capability: EntityCapability = { ...nothing, ...photo };
  return Object.fromEntries(resolvePhotoRows([capability]).map((row) => [row.label, row.value]));
}

describe("resolvePhotoRows", () => {
  it("describes a phone photo in the time and place it was taken", () => {
    const photo = rows({
      takenAt: "2018-03-30T12:14:19", utcOffsetMinutes: -420, dateSource: PHOTO_DATE_SOURCE.embedded,
      cameraMake: "Apple", cameraModel: "iPhone X", lensModel: "iPhone X back dual camera 6mm f/2.4",
      aperture: 2.4, exposureSeconds: 1 / 209, iso: 16, focalLengthMm: 6, focalLength35Mm: 52,
      latitude: 37.76008, longitude: -122.50957,
    });

    expect(photo.Taken).toMatch(/Mar 30, 2018, 12:14\sPM GMT−7/);
    expect(photo).toMatchObject({
      Camera: "Apple iPhone X",
      Exposure: "ƒ/2.4 · 1/209 s · ISO 16",
      "Focal length": "6 mm (52 mm equivalent)",
      Location: "37.76008° N, 122.50957° W",
    });
  });

  it("names a stand-in date as the file's and does not repeat the camera brand", () => {
    const photo = rows({
      takenAt: "2021-06-01T00:30:00", utcOffsetMinutes: 345, dateSource: PHOTO_DATE_SOURCE.fileModified,
      cameraMake: "NIKON CORPORATION", cameraModel: "NIKON D90", exposureSeconds: 2.5,
    });

    expect(photo.Taken).toBeUndefined();
    expect(photo["File date"]).toContain("GMT+5:45");
    expect(photo).toMatchObject({ Camera: "NIKON D90", Exposure: "2.5 s" });
  });

  it("has nothing to show for an image without metadata", () => {
    expect(rows({})).toEqual({});
  });
});
