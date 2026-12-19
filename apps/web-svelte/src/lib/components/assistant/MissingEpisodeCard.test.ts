import { fireEvent, render, screen } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { ProviderEpisodeCandidate } from "$lib/api/generated/model";
import MissingEpisodeCard from "./MissingEpisodeCard.svelte";

const commitEntityRequest = vi.fn(async (_entityId: string) => ({ containerEntityId: null, items: [] }));
vi.mock("$lib/api/requests", () => ({ commitEntityRequest: (id: string) => commitEntityRequest(id) }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ canRequestContent: true }) }));

function candidate(localEntityId: string | null): ProviderEpisodeCandidate {
  return {
    seriesId: "series", seriesTitle: "Pocket Critters", seasonNumber: 1, episodeNumber: 12, title: "Sick Day",
    overview: "Pikachu runs a fever.", airDate: "1998-04-01", localEntityId, score: 3, evidence: [],
    request: { kind: "season", pluginId: "tmdb", namespace: "tmdbseason", value: "60572/1" },
  };
}

describe("MissingEpisodeCard", () => {
  it("opens the season's request review when no wanted placeholder exists", () => {
    render(MissingEpisodeCard, { candidate: candidate(null), rank: 1 });
    expect(screen.getByText("Not in your library", { exact: false })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Request season/ }))
      .toHaveAttribute("href", "/request/season/60572%2F1?plugin=tmdb&namespace=tmdbseason");
    expect(screen.queryByRole("button", { name: /Play/ })).toBeNull();
  });

  it("requests a wanted placeholder directly", async () => {
    render(MissingEpisodeCard, { candidate: candidate("wanted-id"), rank: 1 });
    await fireEvent.click(screen.getByRole("button", { name: /Request/ }));
    expect(commitEntityRequest).toHaveBeenCalledWith("wanted-id");
    expect(await screen.findByRole("status")).toHaveTextContent("Requested");
  });
});
