<script lang="ts">
  import { Button } from "@prismedia/ui-svelte";
  import type { AssistantSettingChange } from "$lib/api/generated/model";
  import { SETTING_KEYS } from "$lib/api/generated/codes";
  import type { SettingValue } from "$lib/api/settings";
  import { displayNameForEntityKind } from "$lib/entities/entity-codes";
  import { valueAsSubtitlePreferenceTerms } from "$lib/settings/app-settings";

  let { setting, approved }: { setting: AssistantSettingChange; approved: boolean } = $props();

  let expanded = $state(false);
  const heading = $derived(approved ? "Approved" : "Proposed");
  const weighted = $derived(setting.key === SETTING_KEYS.subtitlesPreferredLanguages);
  const providers = $derived(setting.key === SETTING_KEYS.identifyDefaultProviders);

  // Saved proposals can predate the friendly labels. Use the actual values the
  // server will apply, without parsing display text or changing the approval.
  function entries(value: AssistantSettingChange["before"]): Map<string, string> {
    if (weighted) {
      const terms = valueAsSubtitlePreferenceTerms(value as SettingValue, []);
      return new Map(terms.map(({ term, weight }) => [term, weight > 0 ? `+${weight}` : String(weight)]));
    }
    if (providers) return new Map(Object.entries(value as Record<string, string>));
    return new Map();
  }

  const rows = $derived.by(() => {
    const before = entries(setting.before);
    const after = entries(setting.after);
    return [...new Set([...after.keys(), ...before.keys()])].map(key => ({
      key, name: providers ? displayNameForEntityKind(key) : key,
      before: before.get(key), after: after.get(key), changed: before.get(key) !== after.get(key),
    }));
  });
  const changes = $derived(rows.filter(row => row.changed));
  const unchanged = $derived(rows.length - changes.length);
</script>

{#if rows.length}
  <div class="mt-2.5 overflow-hidden rounded-sm border border-border-subtle bg-surface-2/60">
    <table class="w-full table-fixed text-left text-sm tabular-nums [overflow-wrap:anywhere]">
      <thead class="text-xs text-text-secondary">
        <tr>
          <th scope="col" class="w-2/5 px-2.5 py-2 font-medium">{weighted ? "Term" : "Media type"}</th>
          <th scope="col" class="px-2 py-2 text-right font-medium">Before</th>
          <th scope="col" class="px-2.5 py-2 text-right font-medium">{heading}</th>
        </tr>
      </thead>
      <tbody>
        {#each expanded || !changes.length ? rows : changes as row (row.key)}
          <tr class="border-t border-border-subtle">
            <th scope="row" class="px-2.5 py-1.5 font-normal">{row.name}</th>
            <td class="px-2 py-1.5 text-right text-text-secondary">{row.before ?? (weighted ? "None" : "Automatic")}</td>
            <td class="px-2.5 py-1.5 text-right" class:font-semibold={row.changed} class:text-text-secondary={!row.changed}>
              {row.after ?? (weighted ? "Removed" : "Automatic")}
            </td>
          </tr>
        {/each}
      </tbody>
    </table>
    {#if changes.length && unchanged}
      <Button variant="ghost" size="xs" class="w-full rounded-none border-t border-border-subtle text-text-secondary"
        aria-expanded={expanded} onclick={() => (expanded = !expanded)}>
        {expanded ? "Show changes only" : `Show ${unchanged} unchanged`}
      </Button>
    {/if}
  </div>
{:else}
  <dl class="mt-2.5 grid grid-cols-2 divide-x divide-border-subtle rounded-sm border border-border-subtle bg-surface-2/60">
    <div class="min-w-0 px-3 py-2">
      <dt class="text-mono-sm text-text-muted">Before</dt>
      <dd class="mt-0.5 text-sm [overflow-wrap:anywhere] text-text-secondary">{setting.beforeLabel}</dd>
    </div>
    <div class="min-w-0 px-3 py-2">
      <dt class="text-mono-sm text-text-muted">{heading}</dt>
      <dd class="mt-0.5 text-sm font-semibold [overflow-wrap:anywhere] text-text-primary">{setting.afterLabel}</dd>
    </div>
  </dl>
{/if}
