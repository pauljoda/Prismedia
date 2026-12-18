<script lang="ts">
  import { page } from "$app/state";
  import { goto } from "$app/navigation";
  import { ArrowUpRight, ChevronRight, Search, ShieldUser } from "@lucide/svelte";
  import { Button, Panel } from "@prismedia/ui-svelte";
  import { fetchSettings } from "$lib/api/settings";
  import { buildHrefWithFrom } from "$lib/back-navigation";
  import SettingsHeader from "$lib/components/settings/SettingsHeader.svelte";
  import ServerHealth from "$lib/components/settings/ServerHealth.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import { indexSettings, searchSettings, type DirectoryIndex } from "$lib/settings/settings-directory";
  import { settingsDirectoryIcon, visibleSettingsSections } from "$lib/settings/settings-section-catalog";
  import { useSession } from "$lib/stores/session.svelte";

  const session = useSession();
  const sections = $derived(visibleSettingsSections(session));
  let index = $state.raw<DirectoryIndex>(new Map());
  let loading = $state(false);
  let unavailable = $state(false);
  let attempt = $state(0);
  let query = $derived(page.url.searchParams.get("q") ?? "");
  const searching = $derived(!!query.trim());
  const groups = $derived(searchSettings(sections, index, query));
  const count = $derived(groups.reduce((sum, group) => sum + group.entries.length, 0));

  function updateQuery(value: string) {
    query = value;
    const url = new URL(page.url);
    if (value) url.searchParams.set("q", value);
    else url.searchParams.delete("q");
    void goto(url, { replaceState: true, noScroll: true, keepFocus: true, state: page.state });
  }

  function destination(path: string, key?: string) {
    const href = key ? path + "?setting=" + encodeURIComponent(key) : path;
    return searching ? buildHrefWithFrom(href, "/settings?q=" + encodeURIComponent(query)) : href;
  }

  $effect(() => {
    void attempt;
    index = new Map();
    loading = unavailable = false;
    if (!session.canManageServer || !session.isAdmin) return;
    const controller = new AbortController();
    const { signal } = controller;
    loading = true;
    void fetchSettings({ signal }).then(catalog => {
      if (!signal.aborted) index = indexSettings(catalog);
    }).catch(() => {
      if (!signal.aborted) unavailable = true;
    }).finally(() => {
      if (!signal.aborted) loading = false;
    });
    return () => controller.abort();
  });
</script>

<svelte:head>
  <title>Settings · Prismedia</title>
</svelte:head>

{#if !session.canManageServer}
  <StatePlaceholder
    icon={ShieldUser}
    title="Settings access required"
    description="Ask an administrator for access to manage server settings or libraries."
  />
{:else}
  <div class="min-w-0 space-y-5">
    <SettingsHeader
      title="Settings"
      icon={settingsDirectoryIcon}
      searchLabel="Search settings"
      bind:query={() => query, updateQuery}
      loading={loading && searching}
    />

    {#if session.isAdmin && !searching}
      <ServerHealth compact />
    {/if}

    {#if unavailable}
      <div class="flex flex-wrap items-center justify-between gap-2 text-sm text-text-muted" role="status">
        <span>Setting names couldn’t load. You can still search sections.</span>
        <Button variant="secondary" size="sm" onclick={() => attempt++}>Retry</Button>
      </div>
    {/if}

    {#if searching && count > 0}
      <p class="text-sm text-text-muted" role="status">{count} matching {count === 1 ? "section" : "sections"}</p>
    {/if}

    {#if groups.length}
      <div class="directory-grid grid items-start gap-5">
        {#each groups as group (group.category)}
          <section class="min-w-0 space-y-2.5">
            <h2 class="text-kicker text-text-secondary">{group.category}</h2>
            <Panel class="divide-y divide-border-subtle">
              {#each group.entries as { section, matches } (section.id)}
                {@const SectionIcon = section.icon}
                <div>
                  <a
                    href={destination(section.href)}
                    style:--settings-accent={section.accent}
                    class="group flex items-center gap-3 p-3.5"
                  >
                    <span class="settings-section-icon grid size-9 shrink-0 place-items-center rounded-sm border shadow-well">
                      <SectionIcon class="size-4" aria-hidden="true" />
                    </span>
                    <span class="min-w-0 flex-1">
                      <span class="block text-sm font-medium text-text-primary">{section.title}</span>
                      <span class="mt-0.5 block text-xs leading-relaxed text-text-muted">{section.description}</span>
                    </span>
                    <ChevronRight class="size-4 shrink-0 text-text-disabled group-hover:text-text-primary" aria-hidden="true" />
                  </a>
                  {#each matches as match (match.key)}
                    <a
                      href={destination(section.href, match.key)}
                      class="flex items-center justify-between gap-2 border-t border-border-subtle py-2.5 pl-5 pr-3.5 text-sm text-text-secondary"
                    >
                      <span>{match.label}</span>
                      <ArrowUpRight class="size-4 shrink-0 text-text-muted" aria-hidden="true" />
                    </a>
                  {/each}
                </div>
              {/each}
            </Panel>
          </section>
        {/each}
      </div>
    {:else if loading}
      <StatePlaceholder icon={Search} title="Searching settings" busy />
    {:else}
      <StatePlaceholder icon={Search} title="No matching settings" description="Try another name or keyword.">
        <Button variant="secondary" onclick={() => updateQuery("")}>Clear search</Button>
      </StatePlaceholder>
    {/if}
  </div>
{/if}

<style>
  .directory-grid {
    grid-template-columns: repeat(auto-fit, minmax(min(100%, 19rem), 1fr));
  }

  .settings-section-icon {
    border-color: color-mix(in srgb, var(--settings-accent) 22%, var(--color-border-subtle));
    background: color-mix(in srgb, var(--settings-accent) 7%, var(--color-surface-1));
    color: color-mix(in srgb, var(--settings-accent) 78%, var(--color-text-secondary));
  }

  a {
    overflow-wrap: anywhere;
    border-radius: var(--radius-sm);
    transition: background-color var(--duration-fast);
  }

  a:hover, a:focus-visible {
    background: var(--color-surface-2);
  }
</style>
