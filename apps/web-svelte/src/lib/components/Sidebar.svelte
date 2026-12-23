<script lang="ts">
  import { activeNavigationPath } from "$lib/app-routes";
  import {
    BookOpen,
    Check,
    ChevronRight,
    Eye,
    EyeOff,
    GripVertical,
    PanelLeftClose,
    PanelLeftOpen,
    Pencil,
    Plus,
    RotateCcw,
    Trash2,
  } from "@lucide/svelte";
  import { dragHandle, dragHandleZone, SHADOW_ITEM_MARKER_PROPERTY_NAME } from "svelte-dnd-action";
  import { resolve } from "$app/paths";
  import { page } from "$app/state";
  import { TextInput, Button, buttonVariants, Collapsible, cn, prefersReducedMotion, SelectionGlide } from "@prismedia/ui-svelte";
  import { useNavCustomization } from "$lib/stores/nav-customization.svelte";
  import { appShellNavIconMap } from "./app-shell-nav-icon-map";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import LogoMark from "./LogoMark.svelte";
  import ChangelogDialog from "./ChangelogDialog.svelte";
  import UserChip from "./auth/UserChip.svelte";
  import { APP_VERSION, fetchReleaseUpdateStatus, type ReleaseUpdateStatus } from "$lib/version";

  interface Props {
    collapsed: boolean;
    onToggle: () => void;
  }

  let { collapsed, onToggle }: Props = $props();
  const nsfw = useNsfw();

  const nav = useNavCustomization();

  let hovered = $state(false);
  let releaseStatus = $state<ReleaseUpdateStatus | null>(null);

  const editing = $derived(nav.editing);
  // Editing always needs labels, so force the rail open while editing.
  let keyboardFocus = $state(false);
  const isExpanded = $derived(!collapsed || hovered || keyboardFocus || editing);
  const brandLogoSize = $derived(isExpanded ? 32 : 28);
  const updateAvailable = $derived(releaseStatus?.updateAvailable === true);
  // Surface the running build's channel (dev/alpha/beta); release is the default and stays clean.
  const channelLabel = $derived.by(() => {
    const channel = releaseStatus?.channel?.trim().toLowerCase();
    if (!channel || channel === "release") return null;
    return channel;
  });
  const pathname = $derived(activeNavigationPath(page.url.pathname));
  const docsHref = "https://pauljoda.github.io/Prismedia/";

  // --- Drag-and-drop edit state ---------------------------------------------
  interface DndItem {
    id: string;
    href: string;
    label: string;
    icon: string;
    color: string;
    hidden: boolean;
  }
  interface DndSection {
    id: string;
    label: string;
    items: DndItem[];
  }

  const flipMs = $derived(prefersReducedMotion() ? 0 : 220);
  // Remove svelte-dnd-action's default drop outline; we style the drop zone and
  // placeholder ourselves (see .dnd-drop-target / .dnd-shadow below).
  const dropTargetStyle = {};
  const dropTargetClasses = ["dnd-drop-target"];
  let dndSections = $state<DndSection[]>([]);
  let dragging = $state(false);

  // Mirror the store into the local DnD model while editing and idle. Typing in
  // a label input or dragging mutates the local model directly without writing
  // the store on every change, so this rebuild does not fight the interaction.
  $effect(() => {
    const sections = nav.resolvedSections;
    if (!editing || dragging) return;
    dndSections = sections.map((s) => ({
      id: s.id,
      label: s.label,
      items: s.items.map((i) => ({
        id: i.href,
        href: i.href,
        label: i.label,
        icon: i.icon,
        color: i.color,
        hidden: i.hidden,
      })),
    }));
  });

  // svelte-dnd-action injects a placeholder clone (the "shadow" item) at the
  // hovered drop position; we render it as a sunken slot.
  function isShadow(item: unknown): boolean {
    return !!(item as Record<string, unknown>)[SHADOW_ITEM_MARKER_PROPERTY_NAME];
  }

  function commitLayout() {
    nav.setLayout(
      dndSections.map((s) => ({
        id: s.id,
        label: s.label,
          items: s.items.map((i) => i.href),
      })),
    );
  }

  function onSectionsConsider(e: CustomEvent<{ items: DndSection[] }>) {
    dragging = true;
    dndSections = e.detail.items;
  }
  function onSectionsFinalize(e: CustomEvent<{ items: DndSection[] }>) {
    dndSections = e.detail.items;
    dragging = false;
    commitLayout();
  }
  function onItemsConsider(sectionId: string, e: CustomEvent<{ items: DndItem[] }>) {
    dragging = true;
    dndSections = dndSections.map((s) => (s.id === sectionId ? { ...s, items: e.detail.items } : s));
  }
  function onItemsFinalize(sectionId: string, e: CustomEvent<{ items: DndItem[] }>) {
    dndSections = dndSections.map((s) => (s.id === sectionId ? { ...s, items: e.detail.items } : s));
    dragging = false;
    commitLayout();
  }

  function renameLocal(sectionId: string, label: string) {
    dndSections = dndSections.map((s) => (s.id === sectionId ? { ...s, label } : s));
  }

  function isActive(href: string): boolean {
    return pathname === href || (href !== "/" && pathname.startsWith(href + "/"));
  }

  $effect(() => {
    void fetchReleaseUpdateStatus().then((status) => {
      releaseStatus = status;
    });
  });
</script>

<aside
  class:compact={!isExpanded}
  onfocusin={(event) => { keyboardFocus = event.target instanceof Element && event.target.matches(":focus-visible"); }}
  onfocusout={() => { keyboardFocus = false; }}
  onmouseenter={() => (hovered = true)}
  onmouseleave={() => (hovered = false)}
  class={cn(
    "sidebar paper fixed left-0 top-0 z-50 flex h-dvh flex-col bg-surface-1 transition-[width] duration-moderate overflow-hidden",
    isExpanded ? "w-60" : "w-14",
  )}
  style:transition-timing-function="var(--ease-mechanical)"
>
  <!-- Logo + collapse toggle -->
  <div
    class={cn(
      "flex h-16 items-center justify-between shrink-0 transition-[padding] duration-moderate",
      isExpanded ? "px-3" : "px-2",
    )}
  >
    <a
      href={resolve("/")}
      aria-label="Home"
      class={cn(
        "flex h-full min-w-0 shrink-0 items-center transition-[gap] duration-moderate",
        isExpanded ? "flex-1 gap-2" : "w-full justify-center gap-0",
      )}
    >
      <span class="grid size-9 shrink-0 place-items-center"><LogoMark size={brandLogoSize} alt="" warm={nsfw.mode === "show"} /></span>
      <div
        class={cn(
          "overflow-hidden transition-[max-width,opacity] duration-moderate",
          isExpanded ? "max-w-[160px] opacity-100" : "max-w-0 opacity-0",
        )}
      >
        <span class="block font-heading text-xl font-semibold leading-none tracking-[-0.025em] text-text-primary">Prismedia</span>
      </div>
    </a>
    <div
      class={cn(
        "shrink-0 overflow-hidden transition-[max-width,opacity] duration-moderate flex items-center justify-end",
        isExpanded ? "max-w-[32px] opacity-100" : "max-w-0 opacity-0",
      )}
    >
      <Button
        variant="ghost"
        size="icon"
        onclick={onToggle}
        aria-label={collapsed ? "Pin sidebar open" : "Collapse sidebar"}
      >
        {#if collapsed}
          <PanelLeftOpen class="h-4 w-4" />
        {:else}
          <PanelLeftClose class="h-4 w-4" />
        {/if}
      </Button>
    </div>
  </div>

  <!-- Navigation -->
  {#if editing}
    <!-- Edit mode: drag to reorder, rename inline, hide/show, add sections -->
    <nav class="flex-1 overflow-y-auto overflow-x-hidden px-2 py-3 scrollbar-hidden">
      <section
        use:dragHandleZone={{
          items: dndSections,
          flipDurationMs: flipMs,
          type: "nav-sections",
          dropTargetStyle,
          dropTargetClasses,
        }}
        onconsider={onSectionsConsider}
        onfinalize={onSectionsFinalize}
        class="space-y-3"
      >
        {#each dndSections as section (section.id)}
          <div
            class={cn(
              "paper rounded-md bg-surface-2 shadow-card",
              isShadow(section) && "dnd-shadow",
            )}
          >
            <!-- Section header -->
            <div class="flex items-center gap-1 px-1.5 py-1.5">
              <span
                use:dragHandle
                aria-label="Reorder section"
                class="drag-handle flex h-7 w-5 cursor-grab items-center justify-center text-text-disabled hover:text-text-muted"
              >
                <GripVertical class="h-4 w-4" />
              </span>
              <TextInput
                value={section.label}
                oninput={(e) => renameLocal(section.id, e.currentTarget.value)}
                onchange={(e) => nav.renameSection(section.id, e.currentTarget.value.trim() || section.label)}
                onblur={(e) => nav.renameSection(section.id, e.currentTarget.value.trim() || section.label)}
                aria-label="Section name"
                maxlength={40}
                class="min-w-0 flex-1 tabular-nums text-xs"
              />
              <Button variant="destructive" size="sm"
                type="button"
                class="size-7 p-0 text-destructive"
                aria-label="Delete section"
                disabled={dndSections.length <= 1}
                onclick={() => nav.removeSection(section.id)}
              >
                <Trash2 class="h-3.5 w-3.5" />
              </Button>
            </div>

            <!-- Section items -->
            <ul
              use:dragHandleZone={{
                items: section.items,
                flipDurationMs: flipMs,
                type: "nav-items",
                dropTargetStyle,
                dropTargetClasses,
              }}
              onconsider={(e) => onItemsConsider(section.id, e)}
              onfinalize={(e) => onItemsFinalize(section.id, e)}
              class="min-h-[10px] space-y-0.5 px-1.5 pb-1.5"
            >
              {#each section.items as item (item.id)}
                {@const Icon = appShellNavIconMap[item.icon]}
                <li
                  class={cn(
                    "flex items-center gap-1.5 rounded-sm bg-surface-3 px-1.5 py-1.5 shadow-card",
                    item.hidden && "opacity-45",
                    isShadow(item) && "dnd-shadow",
                  )}
                >
                  <span
                    use:dragHandle
                    aria-label="Reorder item"
                    class="drag-handle flex h-6 w-4 cursor-grab items-center justify-center text-text-disabled hover:text-text-muted"
                  >
                    <GripVertical class="h-3.5 w-3.5" />
                  </span>
                  <div class="flex w-5 shrink-0 items-center justify-center">
                    {#if Icon}
                      <Icon class="h-4 w-4" color={item.color} />
                    {/if}
                  </div>
                  <span class="min-w-0 flex-1 truncate text-sm text-text-primary">{item.label}</span>
                  <Button variant="ghost" size="sm"
                    type="button"
                    class="size-7 p-0"
                    aria-label={item.hidden ? "Show item" : "Hide item"}
                    onclick={() => nav.toggleHidden(item.href)}
                  >
                    {#if item.hidden}
                      <EyeOff class="h-4 w-4" />
                    {:else}
                      <Eye class="h-4 w-4" />
                    {/if}
                  </Button>
                </li>
              {/each}
            </ul>
          </div>
        {/each}
      </section>

      <Button variant="ghost" size="sm" type="button" class="mt-3 w-full border border-dashed" onclick={() => nav.addSection("New Section")}>
        <Plus class="h-4 w-4" />
        <span>Add section</span>
      </Button>
    </nav>
  {:else}
    <!-- Normal mode -->
    <nav class="flex-1 overflow-y-auto overflow-x-hidden pb-3 pt-1 scrollbar-hidden" {@attach SelectionGlide.attach}>
      {#each nav.visibleSections as section (section.id)}
        <Collapsible.Root class="mb-2"
          bind:open={() => !isExpanded || !section.collapsed, () => nav.toggleSectionCollapsed(section.id)}>
          <Collapsible.Trigger
            tabindex={isExpanded ? 0 : -1}
            class={cn(
              "group/sec flex w-full items-center gap-1 overflow-hidden whitespace-nowrap px-[1.15rem] pb-1 pt-1.5 text-left text-caption font-medium text-text-disabled transition-[max-height,opacity,color,padding] duration-moderate hover:text-text-secondary",
              isExpanded ? "max-h-8 opacity-100" : "max-h-0 py-0 opacity-0",
            )}
          >
            {section.label}
            <ChevronRight
              class={cn(
                "size-3 opacity-0 transition-[transform,opacity] duration-fast group-hover/sec:opacity-100",
                section.collapsed ? "opacity-100" : "rotate-90",
              )}
              aria-hidden="true"
            />
          </Collapsible.Trigger>
          <div
            class={cn(
              "mx-auto mb-2 w-6 separator transition-[max-height,opacity] duration-moderate overflow-hidden",
              !isExpanded ? "max-h-2 opacity-100" : "max-h-0 opacity-0",
            )}
          ></div>
          <Collapsible.Content>
          <ul class="flex flex-col gap-0.5 px-2">
            {#each section.items as item (item.href)}
              {@const Icon = appShellNavIconMap[item.icon]}
              {@const active = isActive(item.href)}
              <li>
                <a
                  href={resolve(item.href as "/")}
                  aria-current={active ? "page" : undefined}
                  class={cn(
                    "nav-row glide-item group flex h-[2.15rem] items-center whitespace-nowrap rounded-md px-2.5 text-[0.875rem] font-medium transition-[color,transform] duration-fast active:scale-[0.985]",
                    active
                      ? "font-semibold text-text-primary"
                      : "text-text-secondary hover:text-text-primary",
                  )}
                  title={!isExpanded ? item.label : undefined}
                >
                  <div class="w-5 flex items-center justify-center shrink-0">
                    {#if Icon}
                      <Icon class="nav-icon size-[1.15rem]" color={item.color} strokeWidth={1.9} />
                    {/if}
                  </div>
                  <div
                    class={cn(
                      "overflow-hidden transition-[max-width,opacity] duration-moderate",
                      isExpanded ? "max-w-[160px] opacity-100 ml-3" : "max-w-0 opacity-0 ml-0",
                    )}
                  >
                    {item.label}
                  </div>
                </a>
              </li>
            {/each}
          </ul>
          </Collapsible.Content>
        </Collapsible.Root>
      {/each}
    </nav>
  {/if}

  <!-- Footer actions -->
  <div class="shrink-0 space-y-1 px-3 py-3">
    {#if editing}
      <Button variant="ghost" size="sm"
        type="button"
        onclick={() => nav.reset()}
        class="group flex h-8 w-full items-center overflow-hidden whitespace-nowrap h-auto whitespace-normal"
        title={!isExpanded ? "Reset navigation" : undefined}
      >
        <div class="flex w-8 shrink-0 items-center justify-center">
          <RotateCcw class="h-4 w-4" />
        </div>
        <span class="ml-1 text-mono-sm">Reset to default</span>
      </Button>
    {/if}

    {#if isExpanded}
      <div class="flex items-center gap-1 text-text-muted">
        <ChangelogDialog version={APP_VERSION}>
          <span
            class="flex h-8 items-center gap-2 rounded-sm px-2 text-caption transition-colors duration-fast hover:bg-surface-3 hover:text-text-primary"
          >
            {#if updateAvailable}<span class="led led-sm led-active"></span><span class="sr-only">Update available</span>{/if}
            {(releaseStatus?.localVersion ?? APP_VERSION).split("+")[0]}{channelLabel ? ` ${channelLabel}` : ""}
          </span>
        </ChangelogDialog>
        <a class={cn(buttonVariants({ variant: "ghost", size: "icon-sm" }), "ml-auto")} href={docsHref} target="_blank" rel="noopener noreferrer"
          aria-label="Open Prismedia documentation" title="Docs">
          <BookOpen class="size-4" />
        </a>
        <Button
          variant={editing ? "default" : "ghost"}
          size="icon-sm"
          onclick={() => nav.toggleEdit()}
          aria-pressed={editing}
          aria-label={editing ? "Done editing navigation" : "Edit navigation"}
          title={editing ? "Done" : "Edit navigation"}
        >
          {#if editing}<Check class="size-4" />{:else}<Pencil class="size-4" />{/if}
        </Button>
      </div>
    {/if}
    <UserChip expanded={isExpanded} />
  </div>
</aside>

<style>
  .sidebar {
    box-shadow: 3px 0 6px rgb(0 0 0 / 0.24), 10px 0 28px rgb(0 0 0 / 0.24);
  }

  .nav-row :global(.nav-icon) {
    transition: transform var(--duration-normal) var(--ease-settle);
  }

  .nav-row:hover :global(.nav-icon),
  .nav-row[aria-current] :global(.nav-icon) {
    transform: scale(1.12);
  }

  /* Rearranging: the slot a sheet came from, and the list that will take it. */
  :global(.dnd-drop-target) {
    outline: none !important;
    border-radius: var(--radius-md);
    background: var(--color-bg);
    box-shadow: var(--shadow-well);
  }

  :global(.dnd-shadow) {
    border-radius: var(--radius-sm) !important;
    background: var(--color-bg) !important;
    box-shadow: var(--shadow-well) !important;
  }

  :global(.dnd-shadow *) {
    visibility: hidden;
  }
</style>
