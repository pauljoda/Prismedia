using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Capabilities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Plugins;

namespace Prismedia.Infrastructure.Assistant;

internal sealed partial class EfMetadataMonitor {
    // Durable grants. A zero mask is the original description and rating approval.
    private const int DateGrant = 1, CreditGrant = 2, ArtworkGrant = 4, EpisodeGrant = 8, GenreGrant = 16, StudioGrant = 32, CollectionGrant = 64, VisionGrant = 128, FrameGrant = 256;
    private static int Encode(MetadataCoverage scope) => (scope.Dates ? DateGrant : 0) | (scope.Credits ? CreditGrant : 0)
        | (scope.Artwork ? ArtworkGrant : 0) | (scope.EpisodeIds ? EpisodeGrant : 0)
        | (scope.Genres ? GenreGrant : 0) | (scope.Studios ? StudioGrant : 0) | (scope.Collections ? CollectionGrant : 0)
        | (scope.Artwork && scope.Vision ? VisionGrant : 0) | (scope.Frames ? FrameGrant : 0);
    private static MetadataCoverage Decode(int mask) => new((mask & DateGrant) != 0, (mask & CreditGrant) != 0,
        (mask & ArtworkGrant) != 0, (mask & EpisodeGrant) != 0, (mask & GenreGrant) != 0,
        (mask & StudioGrant) != 0, (mask & CollectionGrant) != 0, (mask & VisionGrant) != 0, (mask & FrameGrant) != 0);

    private static readonly string EpisodeKind = EntityKind.VideoEpisode.ToCode();
    private static readonly string PersonKind = EntityKind.Person.ToCode();
    private static readonly string[] CreditOwners = EntityKindRegistry.All.Where(k => k.OwnsMetadataRelationships).Select(k => k.Code).ToArray();
    private static readonly string[] CreditCodes = [RelationshipKind.Cast.ToCode(), RelationshipKind.Credits.ToCode()];
    private static readonly EntityFileRole[] Covers = [EntityFileRole.Poster, EntityFileRole.Cover];
    private static readonly string[] Dates = [EntityDateType.Release.ToCode(), EntityDateType.FirstAir.ToCode(),
        EntityDateType.Air.ToCode(), EntityDateType.Premiere.ToCode(), EntityDateType.Publication.ToCode(), EntityDateType.TheatricalRelease.ToCode()];

    private static readonly string[] ReleaseDates = [.. Dates, EntityDateType.StreamingRelease.ToCode(),
        EntityDateType.DigitalRelease.ToCode(), EntityDateType.PhysicalRelease.ToCode()];

    private sealed class FillPlan {
        internal bool Matched;
        internal bool VerifiedSeries;
        internal bool RequiresEpisodeId;
        internal Dictionary<string, ParsedEntityDate> Dates { get; } = [];
        internal CreditPatch[] Credits = [];
        internal ExternalIdentity? Episode;
        internal int SeasonNumber;
        internal int EpisodeNumber;
        internal PreparedImage? Image;
        internal StoredOption[]? ArtworkOptions;
        internal string? ArtworkEvidence;
        internal string[] Tags = [];
        internal string? Studio;
        internal Dictionary<string, string> CollectionHints { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed record SavedCredit(Guid Person, string Name, int Order, string Metadata, string Detail);
    private sealed record SavedIdentity(Guid Id, string Provider, string Value);
    internal static string[] ChangedFields(MetadataReviewRow row) =>
        Additions.Read(row).Display().Select(field => field.Label).Distinct().ToArray();

    private sealed record Additions(Dictionary<string, string> Dates, SavedCredit[] Credits, SavedIdentity? Episode, SavedImage? Image,
        SavedLink[]? Links = null, SavedMembership? Membership = null, bool Organized = false) {
        internal bool Any => Organized || Dates.Count > 0 || Credits.Length > 0 || Episode != null || Image != null || Links is { Length: > 0 } || Membership != null;
        internal string Serialize() => JsonSerializer.Serialize(this);
        internal static Additions Read(MetadataReviewRow review) => review.AdditionsJson == null ? new([], [], null, null)
            : JsonSerializer.Deserialize<Additions>(review.AdditionsJson) ?? throw new InvalidDataException("Missing review receipt.");

        internal MetadataAddition[] Display() {
            var values = Dates.Select(date => new MetadataAddition(DateLabel(date.Key.DecodeAs<EntityDateType>()), date.Value)).ToList();
            if (Organized) values.Add(new("Series", "Marked as organized"));
            if (Episode != null) values.Add(new("Episode ID", $"{Episode.Provider} · {Episode.Value}"));
            if (Image != null) values.Add(new(Image.Role == EntityFileRole.Poster.ToCode() ? "Poster" : "Cover", $"{Image.Width} × {Image.Height}"));
            if (Credits.Length > 0) values.Add(new("Credits", string.Join(", ", Credits.Select(c => $"{c.Name} ({c.Detail})"))));
            foreach (var group in (Links ?? []).GroupBy(link => link.Field))
                values.Add(new(group.Key == MetadataPatchField.Tags ? "Genres and tags" : "Studio", string.Join(", ", group.Select(link => link.Title))));
            if (Membership != null) values.Add(new("Collection", Membership.Title));
            return values.ToArray();
        }

        private static string DateLabel(EntityDateType type) => type switch {
            EntityDateType.Air => "Air date", EntityDateType.FirstAir => "First aired", EntityDateType.Premiere => "Premiere",
            EntityDateType.TheatricalRelease => "Theatrical release", EntityDateType.DigitalRelease => "Digital release",
            EntityDateType.StreamingRelease => "Streaming release", EntityDateType.PhysicalRelease => "Physical release",
            EntityDateType.Publication => "Publication", _ => "Release date"
        };
    }

    // A plugin can support multiple external ID namespaces. Its installation ID is not a namespace.
    private async Task<ExternalIdentity[]> LookupIdentitiesAsync(string kind, string? provider,
        IReadOnlyDictionary<string, string> ids, CancellationToken token) {
        if (router == null || ids.Count == 0) return [];
        var identities = new List<ExternalIdentity>();
        foreach (var (key, value) in ids.Take(12)) {
            if (Value(key, 64) == null || Value(value, 200) == null || value.Any(char.IsControl)) continue;
            try { identities.Add(new(key, value)); } catch (ArgumentException) { }
        }
        var routes = await router.ResolveAsync(kind, IdentifyAction.LookupId, identities, token);
        return routes.Where(route => route.PluginId.Equals(provider, StringComparison.OrdinalIgnoreCase)
            && identities.Contains(route.Identity)).Select(route => route.Identity).Distinct().ToArray();
    }

    // Resolve remote evidence before taking the catalog lock. Only verified plugin data enters this plan.
    private async Task PreparePlanAsync(MetadataLease lease, EntityRow entity, MetadataReviewRow review, FillPlan plan,
        EntityMetadataProposal proposal, MetadataFacts facts, IReadOnlyDictionary<string, int> numbers, CancellationToken token, bool manual = false) {
        plan.Matched = true;
        var scope = lease.Coverage;
        var patch = proposal.Patch;
        if (CreditOwners.Contains(entity.KindCode)) {
            if (scope.Genres) plan.Tags = patch.Tags.Take(30).Select(t => Value(t, 120)).OfType<string>().Distinct().ToArray();
            if (scope.Studios) plan.Studio = Value(patch.Studio, 180);
        }
        if (scope.Collections) GatherHints(plan, facts, proposal);
        if (scope.Dates) {
            foreach (var (code, raw) in EntityMetadataDateNormalization.Normalize(patch)) {
                if (!ReleaseDates.Contains(code) || raw == null || raw.Length is not (4 or 7 or 10) && (raw.Length < 11 || raw[10] != 'T')) continue;
                var parsed = EntityDateParser.Parse(raw);
                if (parsed != null && raw.StartsWith(parsed.NormalizedValue, StringComparison.Ordinal)
                    && parsed.SortableValue.Year <= Now.Year + 5) plan.Dates[code] = parsed;
            }
        }
        if (scope.Credits && CreditOwners.Contains(entity.KindCode)) plan.Credits = patch.Credits.Take(50).ToArray();
        if (scope.EpisodeIds && facts.IsEpisode && facts.Parent != null && facts.Ids.Count == 0 && router != null
            && facts.Season is > 0 && facts.Episode is > 0 && numbers.GetValueOrDefault(EntityPositionCodes.Season) == facts.Season
            && numbers.GetValueOrDefault(EntityPositionCodes.Episode) == facts.Episode) {
            var accepted = await LookupIdentitiesAsync(entity.KindCode, review.Provider, patch.ExternalIds, token);
            if (accepted.Length == 1) {
                plan.Episode = accepted[0];
                plan.SeasonNumber = facts.Season.Value;
                plan.EpisodeNumber = facts.Episode.Value;
            }
        }
        if (!scope.Artwork || artwork == null || proposal.Images.Count == 0
            || await db.EntityFiles.AnyAsync(f => f.EntityId == entity.Id && Covers.Contains(f.Role), token)
            || await db.EntityMetadataFields.AnyAsync(f => f.EntityId == entity.Id && f.Field == MetadataPatchField.Images, token)) return;
        if (!manual && !await Current(lease).AnyAsync(token)) return;
        var images = await artwork.RankAsync(EntityKindRegistry.Require(entity.KindCode), proposal.Images, token);
        if (images.Length == 0) review.Reason += " Artwork unavailable or unsuitable.";
        else if (scope.Vision && !manual) await AssessArtworkAsync(lease, facts, proposal, plan, images, token);
        else plan.Image = images[0];
    }

    private async Task<bool> EpisodeAvailableAsync(EntityRow entity, FillPlan plan, CancellationToken token) {
        var ids = new EfEntityExternalIdentityStore(db, clock);
        var owners = await ids.ResolveAsync(EntityKind.VideoEpisode, [plan.Episode!], null, token);
        if (owners.Matches.Count != 0 || entity.ParentEntityId == null) return false;
        var positions = await db.EntityPositions.Where(p => p.EntityId == entity.Id || p.EntityId == entity.ParentEntityId)
            .Select(p => new { p.EntityId, p.Code, p.Value }).ToListAsync(token);
        return positions.Any(p => p.EntityId == entity.Id && p.Code == EntityPositionCodes.Episode && p.Value == plan.EpisodeNumber)
            && positions.Any(p => p.Code == EntityPositionCodes.Season && p.Value == plan.SeasonNumber)
            && !positions.Any(p => p.Code == EntityPositionCodes.Season && p.Value != plan.SeasonNumber);
    }

    private async Task<Additions> ApplyPlanAsync(EntityRow entity, FillPlan plan, List<MetadataPatchField> protectedFields,
        DateTimeOffset now, CancellationToken token) {
        var id = entity.Id;
        var dates = new Dictionary<string, string>();
        if (plan.Dates.Count > 0 && !protectedFields.Contains(MetadataPatchField.Dates)) {
            var present = await db.EntityDates.Where(d => d.EntityId == id).Select(d => d.Code).ToArrayAsync(token);
            foreach (var (code, date) in plan.Dates) {
                if (present.Any(key => EntityDateTypeRegistry.NormalizeCode(key) == code)) continue;
                db.EntityDates.Add(new() { EntityId = id, Code = code, Value = date.NormalizedValue, SortableValue = date.SortableValue,
                    Precision = date.Precision.ToCode(), UpdatedAt = now });
                dates.Add(code, date.NormalizedValue);
            }
        }
        SavedIdentity? episode = null;
        if (plan.Episode is { } identity && !protectedFields.Contains(MetadataPatchField.ExternalIds)
            && !await db.EntityExternalIds.AnyAsync(e => e.EntityId == id, token)
            && !await db.EntityProviderIdentities.AnyAsync(e => e.EntityId == id, token)) {
            var store = new EfEntityExternalIdentityStore(db, clock);
            await store.WriteAsync(id, [new EntityExternalId(identity)], ExternalIdentityWriteMode.AddMissing, token);
            var row = db.EntityExternalIds.Local.Single(row => row.EntityId == id);
            row.CreatedAt = row.UpdatedAt = now;
            episode = new(row.Id, row.Provider, row.Value);
        }
        SavedCredit[] credits = protectedFields.Contains(MetadataPatchField.Credits) ? [] : await LinkCreditsAsync(entity, plan.Credits, now, token);
        var links = await LinkReferencesAsync(entity, plan, protectedFields, now, token);
        SavedImage? image = null;
        if (plan.Image != null && artwork != null && !protectedFields.Contains(MetadataPatchField.Images)
            && !await db.EntityFiles.AnyAsync(f => f.EntityId == id && Covers.Contains(f.Role), token)) {
            image = new(Guid.Empty, plan.Image.Role.ToCode(), plan.Image.Width, plan.Image.Height, plan.Image.Hash);
        }
        var organized = plan.VerifiedSeries && !entity.IsOrganized;
        if (organized) entity.IsOrganized = true;
        return new(dates, credits, episode, image, links, Organized: organized);
    }

    private async Task<SavedCredit[]> LinkCreditsAsync(EntityRow entity, CreditPatch[] incoming, DateTimeOffset now, CancellationToken token) {
        if (incoming.Length == 0 || await db.EntityRelationshipLinks.AnyAsync(link =>
            link.EntityId == entity.Id && CreditCodes.Contains(link.RelationshipCode), token)) return [];
        var eligible = incoming.Where(c => Value(c.Name, 180) != null && !string.IsNullOrWhiteSpace(c.Role)
            && c.Role.TryDecodeAs<CreditRole>(out _)).ToArray();
        var names = eligible.Select(c => c.Name.Trim()).Distinct().ToArray();
        var people = await Visible(entity.IsNsfw).Where(e => e.KindCode == PersonKind && e.IsNsfw == entity.IsNsfw
            && names.Contains(e.Title) && !e.IsWanted).Select(e => new { e.Id, e.Title }).ToArrayAsync(token);
        var result = new List<SavedCredit>();
        foreach (var group in eligible.GroupBy(c => c.Name.Trim())) {
            var matches = people.Where(p => p.Title == group.Key).ToArray();
            if (matches.Length != 1) continue;
            var roles = group.Select(c => c.Role.DecodeAs<CreditRole>().ToCode()).Distinct().ToArray();
            var characters = group.Select(c => Value(c.Character, 180)).OfType<string>().Distinct().ToArray();
            var metadata = JsonSerializer.Serialize(new { role = roles[0], character = characters.FirstOrDefault(), roles,
                characters = characters.Length > 0 ? characters : null });
            var person = matches[0];
            var order = group.First().SortOrder ?? result.Count;
            db.EntityRelationshipLinks.Add(new() { EntityId = entity.Id, TargetEntityId = person.Id, TargetKindCode = PersonKind,
                RelationshipCode = RelationshipKind.Cast.ToCode(), Label = "Cast", SortOrder = order, MetadataJson = metadata, CreatedAt = now });
            result.Add(new(person.Id, person.Title, order, metadata, string.Join(" / ", roles.Concat(characters))));
        }
        return result.ToArray();
    }

    // Validate the entire receipt before marking even one row for removal.
    private async Task<bool> RevertPlanAsync(MetadataReviewRow review, Additions additions, CancellationToken token) {
        if (!additions.Any) return true;
        var id = review.EntityId;
        var remove = new List<object>();
        var guarded = await db.EntityMetadataFields.Where(f => f.EntityId == id && (f.IsLocked || f.IsCleared))
            .Select(f => f.Field).ToArrayAsync(token);
        if (additions.Dates.Count > 0 && guarded.Contains(MetadataPatchField.Dates)
            || additions.Episode != null && guarded.Contains(MetadataPatchField.ExternalIds)
            || additions.Image != null && guarded.Contains(MetadataPatchField.Images)) return false;
        foreach (var (code, value) in additions.Dates) {
            var row = await db.EntityDates.FindAsync([id, code], token);
            var parsed = EntityDateParser.Parse(value);
            if (row == null || parsed == null || row.Value != value || row.UpdatedAt != review.At ||
                row.SortableValue != parsed.SortableValue || row.Precision != parsed.Precision.ToCode()) return false;
            remove.Add(row);
        }
        if (additions.Episode is { } episode) {
            var row = await db.EntityExternalIds.FindAsync([episode.Id], token);
            if (row == null || row.EntityId != id || row.Provider != episode.Provider || row.Value != episode.Value || row.Url != null
                || row.UpdatedAt != review.At || row.CreatedAt != review.At || await db.EntityProviderIdentities.AnyAsync(e => e.EntityId == id, token)) return false;
            remove.Add(row);
        }
        if (additions.Credits.Length > 0) {
            var links = await db.EntityRelationshipLinks.Where(l => l.EntityId == id && CreditCodes.Contains(l.RelationshipCode)).ToArrayAsync(token);
            if (links.Length != additions.Credits.Length) return false;
            foreach (var saved in additions.Credits) {
                var link = links.SingleOrDefault(l => l.TargetEntityId == saved.Person && l.RelationshipCode == RelationshipKind.Cast.ToCode());
                if (link == null || link.CreatedAt != review.At || link.TargetKindCode != PersonKind || link.SortOrder != saved.Order
                    || link.MetadataJson == null || !JsonNode.DeepEquals(JsonNode.Parse(link.MetadataJson), JsonNode.Parse(saved.Metadata))) return false;
                remove.Add(link);
            }
        }
        if (additions.Image is { } image) {
            var row = await db.EntityFiles.FindAsync([image.Id], token);
            if (artwork == null || row == null || row.EntityId != id || row.UpdatedAt != review.At
                || await db.EntityFiles.AnyAsync(file => file.Path == row.Path && file.Id != row.Id, token)
                || !await artwork.UnchangedAsync(row, image, token)) return false;
            remove.Add(row);
        }
        if (!await VerifyReferencesAsync(review, additions, remove, token)) return false;
        db.RemoveRange(remove);
        return true;
    }
}
