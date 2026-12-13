/**
 * Photos marked for deletion while reviewing. Nothing is deleted until the person confirms it for all of
 * them at once, so the marks only live in this browser and survive closing the page.
 */
export class PhotoTrash {
  readonly #key: string;
  ids = $state.raw<string[]>([]);

  constructor(userId: string) {
    this.#key = `prismedia:photo-trash:${userId}`;
    this.ids = this.#read();
  }

  has(id: string): boolean {
    return this.ids.includes(id);
  }

  add(ids: string[]): void {
    this.#write([...this.#read(), ...ids]);
  }

  /** Takes photos out, because they are kept after all or their files are gone. */
  remove(ids: string[]): void {
    const removed = new Set(ids);
    this.#write(this.#read().filter((id) => !removed.has(id)));
  }

  // Each change starts from what is stored, so a second open tab does not lose its marks.
  #read(): string[] {
    try {
      const stored: unknown = JSON.parse(localStorage.getItem(this.#key) ?? "[]");
      return Array.isArray(stored) ? stored.filter((id): id is string => typeof id === "string") : [];
    } catch {
      return this.ids;
    }
  }

  #write(ids: string[]): void {
    this.ids = [...new Set(ids)];
    try {
      localStorage.setItem(this.#key, JSON.stringify(this.ids));
    } catch {
      // Private browsing can refuse storage; the marks still hold until the page closes.
    }
  }
}

const trashes = new Map<string, PhotoTrash>();

/** The trash of a signed-in user, shared by every page. */
export function photoTrashOf(userId: string): PhotoTrash {
  let trash = trashes.get(userId);
  if (!trash) trashes.set(userId, trash = new PhotoTrash(userId));
  return trash;
}
