/**
 * One Entity detail asked for the moment its card is pressed. The page the press opens takes the answer
 * instead of asking again, so the time between press and release counts towards loading it.
 */
export class EntityHeadStart<T> {
  /** How long an unclaimed answer stays fresh enough to show. */
  private static readonly lifetimeMs = 2_000;

  private pending: { id: string; response: Promise<T>; at: number } | null = null;

  /** Asks for an Entity now, unless the same one is already on its way. */
  public begin(id: string, fetch: () => Promise<T>): void {
    if (this.pending?.id === id && this.isFresh(this.pending.at)) return;
    const response = fetch();
    // An answer nobody claims must not surface as an unhandled failure.
    response.catch(() => undefined);
    this.pending = { id, response, at: Date.now() };
  }

  /** Hands over the pending answer for this Entity once; later reads go to the server. */
  public claim(id: string): Promise<T> | null {
    const pending = this.pending;
    if (pending?.id !== id) return null;
    this.pending = null;
    return this.isFresh(pending.at) ? pending.response : null;
  }

  private isFresh(at: number): boolean {
    return Date.now() - at < EntityHeadStart.lifetimeMs;
  }
}
