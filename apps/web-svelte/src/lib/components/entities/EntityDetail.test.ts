import { fireEvent, render, screen, waitFor, within } from "@testing-library/svelte";
import { FileText, Play } from "@lucide/svelte";
import { createRawSnippet } from "svelte";
import * as navigation from "$app/navigation";
import type { BeforeNavigate } from "$app/navigation";
import { describe, expect, it, vi } from "vitest";
import { ACQUISITION_STATUS, BOOK_RENDITION, CAPABILITY_KIND, ENTITY_KIND, EXTERNAL_ID_PROVIDER, FINGERPRINT_ALGORITHM, MANAGED_REQUEST_PHASE, MANAGED_TRACKING_STATUS, METADATA_PATCH_FIELD, REQUEST_MEDIA_KIND } from "$lib/api/generated/codes";
import type { EntityDetailCard, EntityDetailCardFull } from "$lib/entities/entity-detail";
import type { EntityDetailSection } from "./EntityDetail.svelte";
import EntityDetail from "./EntityDetail.test-harness.svelte";

const finder = vi.hoisted(() => ({
  getContentScope: vi.fn(),
  setContentScope: vi.fn(async () => ({ status: 204 })),
  checkContentFinder: vi.fn(async () => ({ status: 200, data: 2 })),
}));
vi.mock("$lib/api/generated/prismedia", async importOriginal => ({
  ...await importOriginal<typeof import("$lib/api/generated/prismedia")>(),
  ...finder,
}));

function buildCard(): EntityDetailCard {
  return {
    entity: {
      id: "video-1",
      kind: "video",
      title: "Big Buck Bunny",
      subtitle: null,
      thumbnailUrl: null,
      href: "/videos/video-1",
      parentEntityId: null,
      capabilities: [],
      childrenByKind: [],
    },
    kindLabel: "Video",
    hero: null,
    poster: null,
    posterCard: null,
    description: null,
    rating: { value: 0, max: 5 },
    flags: [
      { code: "favorite", label: "Favorite", active: false },
      { code: "organized", label: "Organized", active: false },
    ],
    tags: [],
    links: [],
    providerIdentity: null,
    files: [],
    presentCapabilities: [],
  } as EntityDetailCard;
}

describe("EntityDetail", () => {
  function musicDetail(kind: EntityDetailCard["entity"]["kind"] = ENTITY_KIND.musicArtist) {
    const card = buildCard();
    card.entity.kind = kind;
    card.entity.id = "music-1";
    card.description = "A music collection";
    return {
      card, admin: true, ai: { enabled: true, upgradeReady: true },
      acquisition: { monitorActive: true, monitorUnavailableReason: null },
      tabs: [
        { id: "details", label: "Details", sections: ["description"] },
        { id: "acquisition", label: "Acquisition", sections: ["description"] },
      ],
    };
  }

  it.each([ENTITY_KIND.musicArtist, ENTITY_KIND.audioLibrary, ENTITY_KIND.audioTrack])(
    "loads AI Management on demand next to Acquisition for %s and scopes checks to that item",
    async kind => {
      vi.clearAllMocks();
      finder.getContentScope.mockResolvedValueOnce({
        status: 200, data: { globalEnabled: true, enabled: true, localEnabled: null, retryable: 2, finding: null },
      });
      render(EntityDetail, { props: musicDetail(kind) });
      expect(screen.getAllByRole("tab").map(tab => tab.textContent?.trim())).toEqual(["Details", "AI Management", "Acquisition"]);
      expect(finder.getContentScope).not.toHaveBeenCalled();
      await fireEvent.click(screen.getByRole("tab", { name: "AI Management" }));
      expect(await screen.findByText("Inherited · On")).toBeVisible();
      // The shared wrapper gives every tab its panel padding.
      expect(screen.getByText("Find missing content").closest(".detail-tab-sections")).not.toBeNull();
      expect(finder.getContentScope).toHaveBeenCalledWith("music-1");
      await fireEvent.click(screen.getByRole("button", { name: "Check Now" }));
      expect(finder.checkContentFinder).toHaveBeenLastCalledWith({ entityId: "music-1" });
      expect(finder.setContentScope).not.toHaveBeenCalled();
    },
  );

  it("lets an admin override a paused artist without changing other monitors", async () => {
    const data = { globalEnabled: true, localEnabled: null, enabled: false, retryable: 2, finding: null };
    finder.getContentScope.mockResolvedValueOnce({ status: 200, data })
      .mockResolvedValueOnce({ status: 200, data: { ...data, localEnabled: true, enabled: true } });
    render(EntityDetail, { props: { ...musicDetail(), initialTabId: "ai-management" } });
    const choice = await screen.findByRole("button", { name: "Find missing content" });
    choice.focus();
    await fireEvent.keyDown(choice, { key: "ArrowDown" });
    await fireEvent.pointerUp(await screen.findByRole("option", { name: "On here" }));
    expect(finder.setContentScope).toHaveBeenCalledWith("music-1", { enabled: true });
    expect(await screen.findByRole("button", { name: "Check Now" })).toBeEnabled();
  });

  it.each([
    { admin: false },
    { ai: { enabled: false, upgradeReady: true } },
    { ai: { enabled: true, upgradeReady: false } },
    { acquisition: { monitorActive: false, monitorUnavailableReason: "Unavailable" } },
  ])("hides AI Management when access or eligibility is missing %o", override => {
    render(EntityDetail, { props: { ...musicDetail(), ...override } });
    expect(screen.queryByRole("tab", { name: "AI Management" })).not.toBeInTheDocument();
  });

  it("omits external-library origin for a native library entity", () => {
    render(EntityDetail, { card: buildCard() });

    expect(screen.queryByRole("tab", { name: "External library" })).not.toBeInTheDocument();
  });

  it("shows external provenance in a read-only tab while retaining standalone detail content", async () => {
    const card = buildCard();
    card.description = "A gentle rabbit adventure.";
    card.externalLibraryProvenance = externalLibraryProvenance();
    render(EntityDetail, {
      props: {
        card,
        afterBody: createRawSnippet(() => ({ render: () => "<p>Route-specific content</p>" })),
        extraSections: createRawSnippet(() => ({ render: () => "<p>Additional metadata</p>" })),
      },
    });

    expect(screen.getAllByRole("tab").map((tab) => tab.textContent?.trim())).toEqual(["Details", "External library"]);
    expect(screen.getByRole("tab", { name: "Details" })).toHaveAttribute("aria-selected", "true");
    expect(screen.getByText("A gentle rabbit adventure.")).toBeInTheDocument();
    expect(screen.getByText("Route-specific content")).toBeInTheDocument();
    expect(screen.getByText("Additional metadata")).toBeInTheDocument();

    await fireEvent.click(screen.getByRole("tab", { name: "External library" }));

    const panel = screen.getByRole("tabpanel", { name: "External library" });
    expect(within(panel).getByRole("heading", { name: "Radarr" })).toBeInTheDocument();
    expect(within(panel).getByText("Movies on NAS")).toBeInTheDocument();
    expect(within(panel).getByText("Files stay managed by Radarr. Prismedia reads them in place.")).toBeInTheDocument();
    expect(within(panel).queryByRole("link")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Edit External library" })).not.toBeInTheDocument();

    await fireEvent.click(screen.getByRole("tab", { name: "Details" }));
    expect(screen.getByText("Route-specific content")).toBeInTheDocument();
    expect(screen.getByText("Additional metadata")).toBeInTheDocument();
  });

  it("removes a route-provided Acquisition tab for an externally managed entity", () => {
    const card = buildCard();
    card.description = "Externally managed movie";
    card.externalLibraryProvenance = externalLibraryProvenance();

    render(EntityDetail, {
      props: {
        card,
        tabs: [{ id: "acquisition", label: "Acquisition", sections: ["description"] }],
      },
    });

    expect(screen.queryByRole("tab", { name: "Acquisition" })).not.toBeInTheDocument();
    expect(screen.getAllByRole("tab").map((tab) => tab.textContent?.trim())).toEqual([
      "Details",
      "External library",
    ]);
    expect(screen.getByText("Externally managed movie")).toBeInTheDocument();
  });

  it("keeps a Book's format-specific Acquisition tab beside its external library", async () => {
    const card = buildCard();
    card.description = "Book format status";
    card.externalLibraryProvenance = externalLibraryProvenance();

    render(EntityDetail, {
      props: {
        card,
        allowExternalAcquisitionTab: true,
        tabs: [{ id: "acquisition", label: "Acquisition", sections: ["description"] }],
      },
    });

    expect(screen.getAllByRole("tab").map((tab) => tab.textContent?.trim())).toEqual([
      "Acquisition",
      "External library",
    ]);
    await fireEvent.click(screen.getByRole("tab", { name: "Acquisition" }));
    expect(screen.getByRole("tabpanel", { name: "Acquisition" })).toBeInTheDocument();
  });

  it("shows separate linked Book rendition controls across mapped roots", async () => {
    const card = buildCard();
    card.entity.kind = ENTITY_KIND.book;
    card.externalLibraryProvenance = {
      ...externalLibraryProvenance(),
      bookRenditions: ([
        [BOOK_RENDITION.ebook, "ebook-holding", "Ebook root"],
        [BOOK_RENDITION.audiobook, "audio-holding", "Audio root"],
      ] as const).map(([rendition, holdingId, libraryLabel]) => ({
        rendition,
        connectionId: "connection-one",
        connectionName: "LazyLibrarian",
        pluginId: "lazylibrarian",
        libraryRootId: `${holdingId}-root`,
        libraryLabel,
        holding: {
          holdingId,
          item: {
            entityKind: ENTITY_KIND.book,
            remoteId: "OL123W",
            expectedExternalIds: { [EXTERNAL_ID_PROVIDER.openLibraryWork]: "OL123W" },
            bookRendition: rendition,
          },
          status: MANAGED_TRACKING_STATUS.tracking,
        },
        request: {
          requestId: holdingId,
          phase: MANAGED_REQUEST_PHASE.completed,
          updatedAt: "2026-09-23T12:00:00Z",
          problem: null,
        },
      })),
    };
    render(EntityDetail, { card, admin: true });

    await fireEvent.click(screen.getByRole("tab", { name: "External library" }));

    const panel = screen.getByRole("tabpanel", { name: "External library" });
    expect(within(panel).getByRole("heading", { name: "Ebook" })).toBeInTheDocument();
    expect(within(panel).getByRole("heading", { name: "Audiobook" })).toBeInTheDocument();
    expect(within(panel).getByText("Ebook root")).toBeInTheDocument();
    expect(within(panel).getByText("Audio root")).toBeInTheDocument();
    expect(within(panel).getByRole("button", { name: "Ebook settings and activity in LazyLibrarian" })).toBeInTheDocument();
    expect(within(panel).getByRole("button", { name: "Audiobook settings and activity in LazyLibrarian" })).toBeInTheDocument();
    const ebookLink = within(panel).getByRole("link", { name: "Open ebook connected title" });
    const audioLink = within(panel).getByRole("link", { name: "Open audiobook connected title" });
    expect(new URL(ebookLink.getAttribute("href")!, "http://localhost").searchParams.get("rendition"))
      .toBe(BOOK_RENDITION.ebook);
    expect(new URL(audioLink.getAttribute("href")!, "http://localhost").searchParams.get("rendition"))
      .toBe(BOOK_RENDITION.audiobook);
  });

  it("links administrators to the exact identity-pinned connected holding", async () => {
    const card = buildCard();
    card.externalLibraryProvenance = externalLibraryProvenance();
    render(EntityDetail, { card, admin: true });

    await fireEvent.click(screen.getByRole("tab", { name: "External library" }));
    const link = screen.getByRole("link", { name: "Open Radarr connected title" });
    const url = new URL(link.getAttribute("href")!, "http://localhost");
    expect(url.pathname).toBe("/request/source/connection-one/movie/movie-42");
    expect(JSON.parse(url.searchParams.get("identities")!)).toEqual({ [EXTERNAL_ID_PROVIDER.tmdb]: "42" });
  });

  it("links administrators back to the scoped source when no exact holding is saved", async () => {
    const card = buildCard();
    card.entity.kind = ENTITY_KIND.movie;
    card.externalLibraryProvenance = { ...externalLibraryProvenance(), holding: null };
    render(EntityDetail, { card, admin: true });

    await fireEvent.click(screen.getByRole("tab", { name: "External library" }));
    const link = screen.getByRole("link", { name: "Browse Radarr connected source" });
    const url = new URL(link.getAttribute("href")!, "http://localhost");
    expect(url.pathname).toBe("/request");
    expect(url.searchParams.get("connection")).toBe("connection-one");
    expect(url.searchParams.get("kind")).toBe(REQUEST_MEDIA_KIND.movie);
  });

  it("presents a removed external title as retained history without promising future files", async () => {
    const card = buildCard();
    card.entity.kind = ENTITY_KIND.movie;
    card.entity.hasSourceMedia = false;
    card.externalLibraryProvenance = {
      ...externalLibraryProvenance(),
      holding: { ...externalLibraryProvenance().holding!, status: MANAGED_TRACKING_STATUS.removed },
      request: {
        requestId: "request-one",
        phase: MANAGED_REQUEST_PHASE.remoteRemoved,
        updatedAt: "2026-09-18T12:00:00Z",
        problem: null,
      },
    };
    render(EntityDetail, { card });

    await fireEvent.click(screen.getByRole("tab", { name: "External library" }));

    expect(screen.getByText("Removed from source")).toBeInTheDocument();
    expect(screen.getByText("This title was removed from Radarr. Prismedia retained its metadata and request history.")).toBeInTheDocument();
    expect(screen.queryByText(/When its files are ready/)).not.toBeInTheDocument();
  });

  it("keeps external-library origin independent from metadata-provider identity", () => {
    const card = buildCard();
    card.externalLibraryProvenance = externalLibraryProvenance();
    card.providerIdentity = {
      pluginId: "metadata-router",
      identityNamespace: EXTERNAL_ID_PROVIDER.imdb,
      identityValue: "tt0000042",
      url: null,
    };
    render(EntityDetail, { card });

    expect(screen.getByRole("tab", { name: "External library" })).toBeInTheDocument();
    expect(screen.getByLabelText("Metadata and monitoring source: metadata-router, imdb ID tt0000042"))
      .toBeInTheDocument();
  });

  it("protects the shared editor draft on route navigation and releases the guard after cancel", async () => {
    let guard: ((event: BeforeNavigate) => void) | undefined;
    const hook = vi.spyOn(navigation, "beforeNavigate").mockImplementation((callback) => { guard = callback; });
    const confirm = vi.spyOn(window, "confirm").mockReturnValue(false);
    try {
      render(EntityDetail, { card: buildCard(), onMetadataSave: vi.fn() });
      await fireEvent.click(screen.getByRole("button", { name: "Edit details" }));
      await fireEvent.input(screen.getByRole("textbox", { name: "Title" }), { target: { value: "Unsaved title" } });
      const cancel = vi.fn();
      const event = { type: "link", willUnload: false, cancel } as unknown as BeforeNavigate;
      expect(guard).toBeDefined();
      guard!(event);
      expect(cancel).toHaveBeenCalledOnce();
      expect(screen.getByRole("textbox", { name: "Title" })).toHaveValue("Unsaved title");
      await fireEvent.click(screen.getByRole("button", { name: "Cancel editing" }));
      cancel.mockClear();
      guard!(event);
      expect(cancel).not.toHaveBeenCalled();
      expect(confirm).toHaveBeenCalledOnce();
    } finally {
      hook.mockRestore();
      confirm.mockRestore();
    }
  });

  it("moves detail-tab focus with arrow keys before committing with Enter", async () => {
    const card = buildCard();
    card.description = "Details content";
    card.links = [{ label: "Website", url: "https://example.test" }];
    render(EntityDetail, { card, tabs: [
      { id: "details", label: "Details", sections: ["description"] },
      { id: "links", label: "Links", sections: ["links"] },
    ] });
    const details = screen.getByRole("tab", { name: "Details" });
    const links = screen.getByRole("tab", { name: "Links" });
    details.focus();
    await fireEvent.keyDown(details, { key: "ArrowRight" });
    expect(links).toHaveFocus();
    expect(details).toHaveAttribute("aria-selected", "true");
    await fireEvent.keyDown(links, { key: "Enter" });
    expect(links).toHaveAttribute("aria-selected", "true");
    expect(screen.getByRole("tabpanel", { name: "Links" })).toBeInTheDocument();
  });

  it("renders configured hero action buttons with shared styling", async () => {
    const onClick = vi.fn();
    render(EntityDetail, {
      props: {
        card: buildCard(),
        actionButtons: [
          {
            id: "play-all",
            label: "Play All",
            icon: Play,
            iconFill: "currentColor",
            variant: "primary",
            onClick,
          },
        ],
      },
    });

    const action = screen.getByRole("button", { name: "Play All" });
    expect(action).toHaveClass("h-detail-action", "gap-detail-gap", "px-detail-pad");
    await fireEvent.click(action);

    expect(onClick).toHaveBeenCalledOnce();
  });

  it("renders the explicit provider identity as an external hero chip beside route badges", () => {
    const card = buildCard();
    card.providerIdentity = {
      pluginId: "metadata-router",
      identityNamespace: "CaseSensitive",
      identityValue: "Show:AbC:01:5",
      url: "https://provider.test/items/Show%3AAbC%3A01%3A5",
    };

    const { container } = render(EntityDetail, {
      props: {
        card,
        heroBadges: createRawSnippet(() => ({
          render: () => '<span class="hero-badge wanted">Wanted</span>',
        })),
      },
    });

    const chip = screen.getByRole("link", {
      name: "Metadata and monitoring source: metadata-router, CaseSensitive ID Show:AbC:01:5. Opens provider in a new tab.",
    });
    expect(chip).toHaveAttribute("href", "https://provider.test/items/Show%3AAbC%3A01%3A5");
    expect(chip).toHaveAttribute("target", "_blank");
    expect(chip).toHaveAttribute("rel", "noopener noreferrer");
    expect(chip).toHaveAttribute(
      "title",
      "Metadata and monitoring source: metadata-router, CaseSensitive ID Show:AbC:01:5",
    );
    expect(chip.textContent?.trim()).toBe("metadata-router");
    expect(chip).not.toHaveTextContent("Show:AbC:01:5");
    expect(screen.getByText("Wanted")).toBeInTheDocument();
    expect(container.querySelector(".position-badges")?.children).toHaveLength(2);
  });

  it("renders an inert provider identity chip without promoting ordinary external IDs", () => {
    const card = buildCard();
    card.links = [{ label: "fallback: arbitrary", url: "https://fallback.test", provider: "fallback" }];
    card.providerIdentity = {
      pluginId: "source-plugin",
      identityNamespace: "opaque",
      identityValue: "Value:Keeps:Case",
      url: null,
    };

    const { unmount } = render(EntityDetail, { props: { card } });

    const chip = screen.getByLabelText(
      "Metadata and monitoring source: source-plugin, opaque ID Value:Keeps:Case",
    );
    expect(chip.tagName).toBe("SPAN");
    expect(chip.textContent?.trim()).toBe("source-plugin");
    expect(chip).not.toHaveTextContent("Value:Keeps:Case");

    unmount();

    card.providerIdentity = null;
    render(EntityDetail, { props: { card } });
    expect(screen.queryByLabelText(/Metadata and monitoring source:/)).not.toBeInTheDocument();
  });

  it("renders detail poster artwork through the shared thumbnail component", () => {
    const card = buildCard();
    card.poster = { src: "/covers/book.jpg", alt: "Cover" };
    card.posterCard = {
      aspectRatio: "poster",
      cover: { src: "/covers/book.jpg", alt: "Cover", role: "cover" },
      entity: {
        id: "book-1",
        kind: "book",
        title: "Book One",
        parentEntityId: null,
        sortOrder: null,
        capabilities: [{
          kind: CAPABILITY_KIND.flags,
          isFavorite: null,
          isNsfw: null,
          isOrganized: null,
          isWanted: true,
        }],
        childrenByKind: [],
        relationships: [],
      },
      fit: "cover",
      hover: {
        kind: "image-sequence",
        assets: [
          { src: "/pages/1.jpg", alt: "Page 1", role: "preview" },
          { src: "/pages/5.jpg", alt: "Page 5", role: "preview" },
        ],
      },
    };

    card.entity.capabilities = card.posterCard.entity.capabilities;
    const { container } = render(EntityDetail, {
      props: {
        card,
        posterSize: "large",
        wantedStatus: ACQUISITION_STATUS.waitingForRelease,
      },
    });

    expect(container.querySelector(".poster-frame .entity-thumbnail")).toBeInTheDocument();
    expect(container.querySelector(".poster-frame img")).toHaveAttribute("src", "/covers/book.jpg");
    const status = screen.getByLabelText("Acquisition status: Waiting for release");
    expect(container.querySelector(".hero-title")?.nextElementSibling).toContainElement(status);
    expect(status.closest(".position-badges")).toBeNull();
    expect(container.querySelector(".poster-frame .thumbnail-badges")).toBeNull();
    expect(container.querySelector(".poster-frame [tabindex]")).toBeNull();
  });

  it.each([ENTITY_KIND.book, ENTITY_KIND.movie, ENTITY_KIND.video, ENTITY_KIND.audio, ENTITY_KIND.videoSeason, ENTITY_KIND.comicInstallment])(
    "shows one acquisition status for a wanted %s even without artwork",
    async (kind) => {
      const card = buildCard();
      card.entity.kind = kind;
      card.entity.capabilities = [{ kind: CAPABILITY_KIND.flags, isWanted: true, isFavorite: false, isNsfw: false, isOrganized: false }];
      const { rerender } = render(EntityDetail, { card });
      expect(screen.getByLabelText("Acquisition status: Wanted")).toHaveTextContent("Wanted");
      await rerender({ card, wantedStatus: ACQUISITION_STATUS.downloading });
      expect(screen.getByLabelText("Acquisition status: Downloading")).toHaveTextContent("Downloading");
      expect(screen.queryByLabelText("Acquisition status: Wanted")).not.toBeInTheDocument();
      await rerender({ card: { ...card, entity: { ...card.entity, capabilities: [] } } });
      expect(screen.queryByLabelText(/^Acquisition status:/)).not.toBeInTheDocument();
    },
  );

  it("shows editable poster and header drop zones when artwork is missing", async () => {
    const onMetadataSave = vi.fn().mockResolvedValue(undefined);
    const onImageAssetUpload = vi.fn().mockResolvedValue(undefined);
    const { container, unmount } = render(EntityDetail, {
      props: {
        card: buildCard(),
        onMetadataSave,
        onImageAssetUpload,
      },
    });

    await fireEvent.click(screen.getByRole("button", { name: "Edit details" }));

    expect(screen.getByRole("region", { name: "Artwork" })).toBeInTheDocument();
    await fireEvent.click(screen.getByRole("button", { name: "Edit artwork" }));
    expect(screen.getAllByText("No image")).toHaveLength(2);
    expect(screen.getByRole("button", { name: "Upload poster" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Upload header" })).toBeInTheDocument();
    expect(container.querySelector(".header-asset-placeholder")).not.toBeInTheDocument();
    expect(container.querySelector(".hero button[aria-label='Upload poster']")).not.toBeInTheDocument();
    expect(container.querySelector(".hero button[aria-label='Upload header']")).not.toBeInTheDocument();
    expect(container.querySelector('[data-asset-dropzone="poster"]')).toBeInTheDocument();
    expect(container.querySelector('[data-asset-dropzone="backdrop"]')).toBeInTheDocument();

    unmount();
  });

  it("keeps the poster upload target edit-only with the entity thumbnail shape", async () => {
    const card = buildCard();
    card.entity.kind = "gallery";

    const { container, unmount } = render(EntityDetail, {
      props: {
        card,
        posterSize: "none",
        onMetadataSave: vi.fn().mockResolvedValue(undefined),
        onImageAssetUpload: vi.fn().mockResolvedValue(undefined),
      },
    });

    expect(container.querySelector(".poster-frame")).not.toBeInTheDocument();

    await fireEvent.click(screen.getByRole("button", { name: "Edit details" }));

    const posterThumbnail = container.querySelector<HTMLElement>(".poster-frame .entity-thumbnail");
    const posterFrame = container.querySelector<HTMLElement>(".poster-frame");
    expect(posterFrame).toBeInTheDocument();
    expect(posterFrame?.style.aspectRatio).toBe("1 / 1");
    expect(posterThumbnail?.style.aspectRatio).toBe("1 / 1");

    unmount();
  });

  it("renders caller-provided detail tabs with section mappings and custom content", async () => {
    const card = buildCard();
    card.description = "A gentle rabbit adventure.";
    card.tags = [{ id: "tag-animation", kind: "tag", title: "animation", href: "/tags/tag-animation" }];
    card.files = [{ role: "source", path: "/media/bunny.mp4", mimeType: "video/mp4" }];

    render(EntityDetail, {
      props: {
        card,
        tabs: [
          {
            id: "details",
            label: "Details",
            sections: ["description", "tags"],
          },
          {
            id: "files",
            label: "Files",
            count: 1,
            icon: FileText,
            sections: ["custom-files"],
          },
        ],
        sections: [
          {
            id: "custom-files",
            label: "File Notes",
          },
        ],
        sectionContent: createRawSnippet<[EntityDetailSection]>((section) => ({
          render: () => (section().id === "custom-files" ? "<p>File info panel</p>" : ""),
        })),
      },
    });

    expect(screen.getByRole("tablist", { name: "Detail sections" })).toBeInTheDocument();
    expect(screen.getByRole("tab", { name: "Details" })).toHaveAttribute("aria-selected", "true");
    expect(screen.getByText("A gentle rabbit adventure.")).toBeInTheDocument();
    expect(screen.getByText("animation")).toBeInTheDocument();

    await fireEvent.click(screen.getByRole("tab", { name: "Files 1" }));

    expect(screen.getByRole("tab", { name: "Files 1" })).toHaveAttribute("aria-selected", "true");
    expect(document.querySelector("svg.lucide-file-text")).toBeInTheDocument();
    expect(screen.getByText("File info panel")).toBeInTheDocument();
    expect(screen.queryByText("/media/bunny.mp4")).not.toBeInTheDocument();
    expect(screen.queryByText("A gentle rabbit adventure.")).not.toBeInTheDocument();
  });

  it("renders built-in extended metadata sections without route custom content", async () => {
    const card = {
      ...buildCard(),
      studio: { id: "studio-1", kind: "studio", title: "Blender Foundation", thumbnail: null, roles: [], characters: [] },
      credits: [
        { id: "person-1", kind: "person", title: "Sacha Goedegebure", thumbnail: null, roles: ["director"], characters: [] },
        { id: "person-2", kind: "person", title: "Nathan Vegdahl", thumbnail: null, roles: [], characters: [] },
        { id: "person-3", kind: "person", title: "Jan Morgenstern", thumbnail: null, roles: [], characters: [] },
      ],
      stats: [{ code: "views", label: "Views", value: "1842" }],
      dates: [
        { code: "release", label: "Released", value: "2008-05-30", display: "May 30, 2008", sortable: "2008-05-30" },
      ],
      photo: [],
      technical: [{ label: "Resolution", value: "1920×1080 (1080p)" }],
      fingerprints: [
        { algorithm: FINGERPRINT_ALGORITHM.oshash, value: "a1b2c3d4" },
        { algorithm: FINGERPRINT_ALGORITHM.oshash, value: "e5f6a7b8" },
      ],
      markers: [],
      subtitles: [],
      progress: { index: 12, total: 18, percent: 67, unit: "episodes", mode: "watching", completed: false },
      positions: [{ code: "episode", value: 2, label: "Episode 2" }],
      classification: { value: "animation", label: "Animation", system: "content-type" },
      sources: [{ code: "stash-compat", value: "scene-42" }],
    } satisfies EntityDetailCardFull;

    render(EntityDetail, {
      props: {
        card,
        tabs: [
          {
            id: "metadata",
            label: "Metadata",
            sections: [
              "studio",
              "credits",
              "stats",
              "dates",
              "technical",
              "progress",
              "positions",
              "classification",
              "sources",
              "fingerprints",
            ],
          },
        ],
      },
    });

    expect(screen.getByRole("heading", { name: "Studio 1" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Blender Foundation" })).toHaveAttribute("href", "/studios/studio-1");
    expect(screen.getByRole("heading", { name: "Credits 3" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Sacha Goedegebure" })).toHaveAttribute("href", "/people/person-1");
    expect(screen.getByText("Views")).toBeInTheDocument();
    expect(screen.getByText("1842")).toBeInTheDocument();
    expect(screen.getByText("Released")).toBeInTheDocument();
    expect(screen.getByText("May 30, 2008")).toBeInTheDocument();
    expect(screen.getByText("Resolution")).toBeInTheDocument();
    expect(screen.getByText("1920×1080 (1080p)")).toBeInTheDocument();
    expect(screen.getByText("watching")).toBeInTheDocument();
    expect(screen.getByText("Episode 2")).toBeInTheDocument();
    expect(screen.getByText("animation")).toBeInTheDocument();
    expect(screen.getByText("Stash compat")).toBeInTheDocument();
    expect(screen.getAllByText("Oshash")).toHaveLength(2);
    expect(screen.getByText("a1b2c3d4")).toBeInTheDocument();
    expect(screen.getByText("e5f6a7b8")).toBeInTheDocument();
    for (const name of ["Sources", "Fingerprints"]) {
      expect(screen.getByRole("heading", { name }).closest('[data-slot="card"]')?.querySelector("dl"))
        .toHaveClass("is-stacked", "is-monospace");
    }
    expect(screen.getByRole("heading", { name: "Dates" }).closest('[data-slot="card"]')?.querySelector("dl"))
      .not.toHaveClass("is-stacked");
  });

  it("renders reference sections with non-selectable entity thumbnails", () => {
    const card = {
      ...buildCard(),
      studio: { id: "studio-1", kind: "studio", title: "Blender Foundation", thumbnail: null, roles: [], characters: [] },
      credits: [
        { id: "person-1", kind: "person", title: "Sacha Goedegebure", thumbnail: null, roles: ["director"], characters: [] },
        { id: "person-2", kind: "person", title: "Nathan Vegdahl", thumbnail: null, roles: [], characters: [] },
        { id: "person-3", kind: "person", title: "Jan Morgenstern", thumbnail: null, roles: [], characters: [] },
      ],
      stats: [],
      dates: [],
      photo: [],
      technical: [],
      fingerprints: [],
      markers: [],
      subtitles: [],
      progress: null,
      positions: [],
      classification: null,
      sources: [],
    } satisfies EntityDetailCardFull;

    const { container } = render(EntityDetail, {
      props: {
        card,
        tabs: [{ id: "references", label: "References", sections: ["studio", "credits"] }],
      },
    });

    const thumbnails = container.querySelectorAll(".entity-thumbnail");

    expect(thumbnails).toHaveLength(4);
    expect(screen.getByRole("region", { name: "Studio" })).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Credits" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Blender Foundation" })).toHaveAttribute("href", "/studios/studio-1");
    expect(screen.getByRole("link", { name: /Sacha Goedegebure/ })).toHaveAttribute("href", "/people/person-1");
    // The primary role surfaces as the credit subtitle.
    expect(screen.getByText("Director")).toBeInTheDocument();
    expect(screen.queryByRole("checkbox")).not.toBeInTheDocument();
    expect(container.querySelector(".selection")).not.toBeInTheDocument();
  });

  it("renders tags as links to the tag entity", () => {
    const card = buildCard();
    card.tags = [{ id: "tag-comedy", kind: "tag", title: "COMEDY", href: "/tags/tag-comedy" }];

    render(EntityDetail, { props: { card } });

    expect(screen.getByRole("link", { name: "COMEDY" })).toHaveAttribute("href", "/tags/tag-comedy");
  });

  it("edits the active tab sections and saves a scoped metadata patch", async () => {
    const card = buildCard();
    card.description = "Old description";
    card.links = [{ label: "https://example.test", url: "https://example.test" }];
    const onMetadataSave = vi.fn().mockResolvedValue(undefined);

    render(EntityDetail, {
      props: {
        card,
        tabs: [{ id: "links", label: "Links", sections: ["links"] }],
        onMetadataSave,
      },
    });

    await fireEvent.click(screen.getByRole("button", { name: "Edit Links" }));
    await fireEvent.click(screen.getByRole("button", { name: "Edit https://example.test" }));
    await fireEvent.input(screen.getByRole("textbox", { name: "Links item" }), {
      target: { value: "https://new-link.test" },
    });
    await fireEvent.keyDown(screen.getByRole("textbox", { name: "Links item" }), { key: "Enter" });
    await fireEvent.click(screen.getByRole("button", { name: "Save Links" }));

    expect(onMetadataSave).toHaveBeenCalledWith({
      fields: [METADATA_PATCH_FIELD.urls],
      patch: expect.objectContaining({ urls: ["https://new-link.test"] }),
    });
  });

  it("uses the shared edit grid on untabbed pages and keeps non-editable tags read-only", async () => {
    const card = buildCard();
    card.tags = [{ id: "tag-comedy", kind: "tag", title: "COMEDY", href: "/tags/tag-comedy" }];
    render(EntityDetail, {
      card,
      standaloneMetadataSectionIds: ["links"],
      sections: [{ id: "tags", label: "Tags", editable: false }],
      onMetadataSave: vi.fn().mockResolvedValue(undefined),
    });

    await fireEvent.click(screen.getByRole("button", { name: "Edit details" }));

    expect(within(screen.getByRole("region", { name: "Editable fields" })).getByRole("textbox", { name: "Title" })).toBeInTheDocument();
    expect(within(screen.getByRole("region", { name: "References" })).getByRole("textbox", { name: "New Provider" })).toBeInTheDocument();
    expect(screen.queryByRole("combobox", { name: "Add Tags" })).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: "COMEDY" })).toBeInTheDocument();
  });

  it("previews only normalized changes and can clear a rating without resubmitting the title", async () => {
    const card = { ...buildCard(), rating: { value: 4, max: 5 } };
    const onMetadataSave = vi.fn().mockResolvedValue(undefined);
    render(EntityDetail, { card, onMetadataSave });
    await fireEvent.click(screen.getByRole("button", { name: "Edit details" }));
    const save = screen.getByRole("button", { name: "Save changes" });
    const title = screen.getByRole("textbox", { name: "Title" });
    await fireEvent.input(title, { target: { value: "Changed" } });
    expect(screen.getByText("1 change").parentElement).toHaveTextContent("Title");
    await fireEvent.input(title, { target: { value: card.entity.title + " " } });
    expect(save).toBeDisabled();
    await fireEvent.input(screen.getByRole("spinbutton", { name: "Rating" }), { target: { value: "" } });
    expect(screen.getByText("1 change").parentElement).toHaveTextContent("Rating");
    await fireEvent.click(save);
    expect(onMetadataSave).toHaveBeenCalledWith({
      fields: [CAPABILITY_KIND.rating], patch: expect.objectContaining({ rating: null }),
    });
  });

  it("excludes hidden and non-editable standalone sections from the saved patch", async () => {
    const card = { ...buildCard(), classification: { value: "Author", label: "Known for", system: "kind" } };
    const onMetadataSave = vi.fn().mockResolvedValue(undefined);
    render(EntityDetail, {
      card,
      standaloneMetadataSectionIds: ["classification"],
      sections: [
        { id: "tags", label: "Tags", editable: false },
        { id: "classification", label: "Classification", hidden: true },
      ],
      onMetadataSave,
    });

    await fireEvent.click(screen.getByRole("button", { name: "Edit details" }));
    expect(screen.queryByRole("textbox", { name: "Classification" })).not.toBeInTheDocument();
    await fireEvent.input(screen.getByRole("textbox", { name: "Title" }), { target: { value: "Updated title" } });
    expect(screen.getByRole("textbox", { name: "Title" }).compareDocumentPosition(screen.getByRole("button", { name: "Save changes" })) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Save changes" }));

    expect(onMetadataSave).toHaveBeenCalledWith({
      fields: [METADATA_PATCH_FIELD.title],
      patch: expect.objectContaining({ title: "Updated title" }),
    });
  });

  it("saves shared editable metadata fields through the tab patch", async () => {
    const card = {
      ...buildCard(),
      description: "Old description",
      stats: [{ code: "runtimeMinutes", label: "Runtime", value: "92" }],
      dates: [],
      photo: [],
      technical: [],
      fingerprints: [],
      markers: [],
      subtitles: [],
      progress: null,
      positions: [{ code: "episodeNumber", value: 2, label: "Episode 2" }],
      classification: { value: "movie", label: "Movie", system: "kind" },
      sources: [],
      studio: null,
      credits: [],
    } satisfies EntityDetailCardFull;
    const onMetadataSave = vi.fn().mockResolvedValue(undefined);

    render(EntityDetail, {
      props: {
        card,
        tabs: [{ id: "details", label: "Details", sections: ["description", "stats", "positions", "classification"] }],
        onMetadataSave,
      },
    });

    await fireEvent.click(screen.getByRole("button", { name: "Edit Details" }));
    expect(screen.getByRole("region", { name: "Editable fields" })).toBeInTheDocument();
    const saveAction = screen.getByRole("button", { name: "Save Details" });
    expect(screen.getByRole("textbox", { name: "Classification" }).compareDocumentPosition(saveAction) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    await fireEvent.input(screen.getByRole("textbox", { name: "Title" }), {
      target: { value: "Big Buck Bunny Remastered" },
    });
    await fireEvent.input(screen.getByRole("spinbutton", { name: "Rating" }), {
      target: { value: "4.5" },
    });
    await fireEvent.click(screen.getByRole("button", { name: "Favorite" }));
    await fireEvent.input(screen.getByRole("textbox", { name: "runtimeMinutes Value" }), { target: { value: "94" } });
    await fireEvent.input(screen.getByPlaceholderText("count"), { target: { value: "voteCount" } });
    await fireEvent.input(screen.getByPlaceholderText("12"), { target: { value: "12" } });
    await fireEvent.click(screen.getAllByRole("button", { name: "Add entry" })[0]);
    await fireEvent.input(screen.getByRole("textbox", { name: "episodeNumber Value" }), { target: { value: "3" } });
    await fireEvent.input(screen.getByRole("textbox", { name: "Classification" }), {
      target: { value: "short" },
    });
    await fireEvent.click(screen.getByRole("button", { name: "Save Details" }));

    expect(onMetadataSave).toHaveBeenCalledWith({
      fields: [
        METADATA_PATCH_FIELD.title, CAPABILITY_KIND.rating, METADATA_PATCH_FIELD.flags,
        METADATA_PATCH_FIELD.stats, METADATA_PATCH_FIELD.positions, METADATA_PATCH_FIELD.classification,
      ],
      patch: expect.objectContaining({
        title: "Big Buck Bunny Remastered",
        description: null,
        rating: 4.5,
        flags: { isFavorite: true, isNsfw: false, isOrganized: false },
        stats: { runtimeMinutes: 94, voteCount: 12 },
        positions: { episodeNumber: 3 },
        classification: "short",
      }),
    });
  });

  it("blocks dirty tab navigation until the user discards edits", async () => {
    const card = buildCard();
    card.description = "A visible details tab";
    card.links = [{ label: "https://example.test", url: "https://example.test" }];
    card.externalLibraryProvenance = externalLibraryProvenance();

    render(EntityDetail, {
      props: {
        card,
        tabs: [
          { id: "links", label: "Links", sections: ["links"] },
          { id: "details", label: "Details", sections: ["description"] },
        ],
        onMetadataSave: vi.fn().mockResolvedValue(undefined),
      },
    });

    await fireEvent.click(screen.getByRole("button", { name: "Edit Links" }));
    expect(screen.getByRole("region", { name: "References" })).toBeInTheDocument();
    await fireEvent.click(screen.getByRole("button", { name: "Edit https://example.test" }));
    await fireEvent.input(screen.getByRole("textbox", { name: "Links item" }), {
      target: { value: "https://changed.test" },
    });
    await fireEvent.keyDown(screen.getByRole("textbox", { name: "Links item" }), { key: "Enter" });
    await fireEvent.click(screen.getByRole("tab", { name: "External library" }));

    expect(screen.getByRole("dialog", { name: "Discard unsaved edits?" })).toBeInTheDocument();
    expect(screen.getAllByRole("heading", { name: "Discard unsaved edits?" })).toHaveLength(1);
    expect(screen.getByRole("dialog", { name: "Discard unsaved edits?" })).toHaveAccessibleDescription("Changing tabs will leave the current edit session.");
    expect(screen.getByRole("tab", { name: "Links" })).toHaveAttribute("aria-selected", "true");

    await fireEvent.click(screen.getByRole("button", { name: "Stay here" }));

    await waitFor(() => expect(screen.queryByRole("dialog", { name: "Discard unsaved edits?" })).not.toBeInTheDocument());
    expect(screen.getByRole("tab", { name: "Links" })).toHaveAttribute("aria-selected", "true");

    await fireEvent.click(screen.getByRole("tab", { name: "External library" }));

    await fireEvent.click(screen.getByRole("button", { name: "Discard changes" }));

    expect(screen.getByRole("tab", { name: "External library" })).toHaveAttribute("aria-selected", "true");
    expect(screen.queryByRole("button", { name: "Edit External library" })).not.toBeInTheDocument();
    await waitFor(() => expect(screen.queryByRole("dialog", { name: "Discard unsaved edits?" })).not.toBeInTheDocument());
  });

  it("shows inline validation and disables save for invalid editable fields", async () => {
    const card = buildCard();
    card.links = [{ label: "Site", url: "https://example.test" }];

    render(EntityDetail, {
      props: {
        card,
        tabs: [{ id: "links", label: "Links", sections: ["links"] }],
        onMetadataSave: vi.fn().mockResolvedValue(undefined),
      },
    });

    await fireEvent.click(screen.getByRole("button", { name: "Edit Links" }));
    await fireEvent.input(screen.getByRole("textbox", { name: "Add item" }), { target: { value: "not-a-url" } });
    await fireEvent.click(screen.getByRole("button", { name: "Add item" }));

    expect(screen.getByText("Invalid URL")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Save Links" })).toBeDisabled();
  });

  it("keeps a rejected save beside the footer actions and retains the draft for retry", async () => {
    const onMetadataSave = vi.fn().mockRejectedValueOnce(new Error("Could not save changes")).mockResolvedValueOnce(undefined);
    render(EntityDetail, {
      card: buildCard(),
      onMetadataSave,
    });
    await fireEvent.click(screen.getByRole("button", { name: "Edit details" }));
    await fireEvent.input(screen.getByRole("textbox", { name: "Title" }), { target: { value: "Unsaved title" } });
    await fireEvent.click(screen.getByRole("button", { name: "Save changes" }));

    const error = await screen.findByRole("alert");
    const save = screen.getByRole("button", { name: "Save changes" });
    expect(error).toHaveTextContent("Could not save changes");
    expect(error.compareDocumentPosition(save) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(screen.getByRole("textbox", { name: "Title" })).toHaveValue("Unsaved title");
    expect(save).not.toBeDisabled();

    await fireEvent.click(save);
    expect(onMetadataSave).toHaveBeenCalledTimes(2);
    await waitFor(() => expect(screen.queryByRole("textbox", { name: "Title" })).not.toBeInTheDocument());
  });

  it("edits external IDs separately from URL links", async () => {
    const card = buildCard();
    card.links = [
      { label: "https://example.test", url: "https://example.test" },
      { label: "tmdb: 6515881", url: null, provider: "tmdb" },
    ];
    const onMetadataSave = vi.fn().mockResolvedValue(undefined);

    render(EntityDetail, {
      props: {
        card,
        tabs: [{ id: "links", label: "Links", sections: ["links"] }],
        onMetadataSave,
      },
    });

    await fireEvent.click(screen.getByRole("button", { name: "Edit Links" }));

    expect(screen.queryByText("Links must be absolute http or https URLs.")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Edit https://example.test" })).toBeInTheDocument();
    expect(screen.getByRole("textbox", { name: "tmdb ID" })).toHaveValue("6515881");

    await fireEvent.input(screen.getByRole("textbox", { name: "tmdb ID" }), {
      target: { value: "6515882" },
    });
    await fireEvent.click(screen.getByRole("button", { name: "Save Links" }));

    expect(onMetadataSave).toHaveBeenCalledWith({
      fields: [METADATA_PATCH_FIELD.externalIds],
      patch: expect.objectContaining({
        urls: [],
        externalIds: { tmdb: "6515882" },
      }),
    });
  });

  it("shows provider IDs separately from URL links in the read view", () => {
    const card = buildCard();
    card.links = [
      { label: "The Movie Database", url: "https://www.themoviedb.org/tv/271267" },
      { label: "tmdb: 418214", url: "https://www.themoviedb.org/tv/418214", provider: "tmdb" },
    ];

    const { container } = render(EntityDetail, {
      props: {
        card,
        tabs: [{ id: "links", label: "Links", sections: ["links"] }],
      },
    });

    expect(screen.getByText("Links & Provider IDs")).toBeInTheDocument();
    expect(container.querySelector(".metadata-card-capped")).toBeInTheDocument();
    expect(screen.getByText("Websites")).toBeInTheDocument();
    expect(within(screen.getByRole("region", { name: "Websites" })).getByText("themoviedb.org")).toBeInTheDocument();
    expect(screen.getByText("https://www.themoviedb.org/tv/271267")).toBeInTheDocument();
    expect(screen.getByText("Provider IDs")).toBeInTheDocument();
    expect(screen.getByText("tmdb")).toBeInTheDocument();
    expect(screen.getByText("418214")).toBeInTheDocument();
  });
});

function externalLibraryProvenance(): NonNullable<EntityDetailCard["externalLibraryProvenance"]> {
  return {
    kind: CAPABILITY_KIND.externalLibraryProvenance,
    connectionId: "connection-one",
    connectionName: "Radarr",
    pluginId: "radarr",
    libraryRootId: "library-one",
    libraryLabel: "Movies on NAS",
    holding: {
      holdingId: "holding-one",
      item: {
        entityKind: ENTITY_KIND.movie,
        remoteId: "movie-42",
        expectedExternalIds: { [EXTERNAL_ID_PROVIDER.tmdb]: "42" },
      },
      status: MANAGED_TRACKING_STATUS.released,
    },
  };
}
