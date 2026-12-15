import { browser } from "$app/environment";
import { useSession } from "./session.svelte";

const STORAGE_KEY = "prismedia:recent-searches";
const MAX_RECENT = 8;

function read(key: string | null): string[] {
  if (!browser || !key) return [];
  try {
    const entries: unknown = JSON.parse(localStorage.getItem(key) ?? "[]");
    if (!Array.isArray(entries)) return [];
    const queries = entries.filter((entry): entry is string => typeof entry === "string" && !!entry.trim());
    return [...new Set(queries)].slice(0, MAX_RECENT);
  } catch {
    return [];
  }
}

/**
 * Local storage already separates server origins. Scope history within each origin to
 * the account that chose a result. Sign-in and sign-out both remount the app shell.
 */
export function recentSearches() {
  const userId = useSession().user?.id;
  const key = userId ? `${STORAGE_KEY}:${userId}` : null;
  let value = $state<string[]>(read(key));

  function persist(next: string[]) {
    if (!browser || !key) return;
    value = next;
    try {
      if (next.length === 0) localStorage.removeItem(key);
      else localStorage.setItem(key, JSON.stringify(next));
    } catch {
      // Storage can be disabled or full. Opening the result should still work.
    }
  }

  $effect(() => {
    if (!browser || !key) return;
    try {
      // The previous shared list has no proof of ownership. Never copy it into a profile.
      localStorage.removeItem(STORAGE_KEY);
    } catch {
      // Local storage is optional.
    }
    function sync(event: StorageEvent) {
      if (event.key === key || event.key === null) value = read(key);
    }
    window.addEventListener("storage", sync);
    return () => window.removeEventListener("storage", sync);
  });

  function add(query: string) {
    const trimmed = query.trim();
    if (!trimmed) return;
    persist([trimmed, ...value.filter((s) => s !== trimmed)].slice(0, MAX_RECENT));
  }

  function remove(query: string) {
    persist(value.filter((s) => s !== query));
  }

  function clear() {
    persist([]);
  }

  return {
    get value() {
      return value;
    },
    add,
    remove,
    clear,
  };
}
