import { browser } from "$app/env";

/**
 * One small value this browser remembers for one account, so a cold load can draw what the server is
 * about to confirm. Never the source of truth: the server's answer always replaces it.
 */
export class AccountMemory<T> {
  private readonly key: string | null;

  constructor(name: string, userId: string | undefined, private readonly parse: (value: unknown) => T | null) {
    this.key = browser && userId ? `prismedia:${name}:${userId}` : null;
  }

  /** The remembered value, or null when there is none or it no longer reads as one. */
  read(): T | null {
    if (!this.key) return null;
    try {
      return this.parse(JSON.parse(localStorage.getItem(this.key) ?? "null"));
    } catch {
      return null;
    }
  }

  /** Remembers a value. Storage can be full or disabled, and then the next load simply starts from defaults. */
  write(value: T): void {
    if (!this.key) return;
    try {
      localStorage.setItem(this.key, JSON.stringify(value));
    } catch {
      // Remembering is optional.
    }
  }
}
