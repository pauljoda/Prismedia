using System.Text.Json;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Collections;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Collection rules are hand-written SQL, so these run them against the real schema.</summary>
[Trait("Category", "PostgreSQL")]
public sealed class CollectionRuleEnginePostgresTests : IAsyncLifetime {
    // Noon where the server runs, so that a rule's plain date means the same day in every time zone.
    private static readonly DateTimeOffset Added = new DateTimeOffset(new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Local)).ToUniversalTime();
    private static readonly Guid SomeoneElse = Guid.NewGuid();
    private PostgresTestDatabase _database = null!;

    public async Task InitializeAsync() {
        _database = await PostgresTestDatabase.CreateAsync();
        await using var db = _database.CreateContext();
        AddUser(db, TestUserContext.UserId, "owner");
        AddUser(db, SomeoneElse, "someone-else");
        AddPhoto(db, "loved", new DateTime(2026, 7, 4, 23, 30, 0), "Apple", "iPhone 17 Pro", rating: 5, favorite: true);
        AddPhoto(db, "older", new DateTime(2024, 2, 1, 8, 0, 0), "DJI", "Mini 4 Pro", rating: 2);
        AddPhoto(db, "plain", null, null, null);
        AddPhoto(db, "scan", new DateTime(2025, 5, 1, 9, 0, 0), null, null, dateSource: PhotoDateSource.FileModified);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() {
        if (_database is not null) await _database.DisposeAsync();
    }

    [Theory]
    [InlineData(CollectionRuleField.Rating, CollectionRuleOperator.GreaterEqual, 4, "loved")]
    [InlineData(CollectionRuleField.Rating, CollectionRuleOperator.IsNull, null, "plain,scan")]
    [InlineData(CollectionRuleField.Favorite, CollectionRuleOperator.IsTrue, null, "loved")]
    [InlineData(CollectionRuleField.Favorite, CollectionRuleOperator.IsFalse, null, "older,plain,scan")]
    [InlineData(CollectionRuleField.TakenAt, CollectionRuleOperator.Equals, "2026-07-04", "loved")]
    [InlineData(CollectionRuleField.TakenAt, CollectionRuleOperator.LessThan, "2026-07-04", "older,scan")]
    [InlineData(CollectionRuleField.TakenAt, CollectionRuleOperator.IsNull, null, "plain,scan")]
    [InlineData(CollectionRuleField.TakenAt, CollectionRuleOperator.IsNotNull, null, "loved,older")]
    [InlineData(CollectionRuleField.CreatedAt, CollectionRuleOperator.Between, new[] { "2025-12-01", "2026-01-01" }, "loved,older,plain,scan")]
    [InlineData(CollectionRuleField.CreatedAt, CollectionRuleOperator.GreaterThan, "2026-01-01", "")]
    [InlineData(CollectionRuleField.Camera, CollectionRuleOperator.Contains, "apple iphone", "loved")]
    [InlineData(CollectionRuleField.Camera, CollectionRuleOperator.IsNull, null, "plain,scan")]
    public async Task RulesMatchWhatTheOwnerSeesOnAPhoto(
        CollectionRuleField field,
        CollectionRuleOperator op,
        object? value,
        string expected) {
        await using var db = _database.CreateContext();

        var matches = await EvaluateAsync(db, field, op, value);

        var titles = db.Entities.Where(entity => matches.Select(match => match.EntityId).Contains(entity.Id))
            .Select(entity => entity.Title)
            .Order()
            .ToArray();
        Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries), titles);
    }

    [Fact]
    public async Task EveryRuleFieldRunsAgainstTheCurrentSchema() {
        await using var db = _database.CreateContext();

        foreach (var field in Enum.GetValues<CollectionRuleField>()) {
            foreach (var op in Enum.GetValues<CollectionRuleOperator>()) {
                foreach (var value in new object?[] { null, true, 1, "2026-01-01", new[] { "a", "b" }, new[] { 1, 2 } }) {
                    try {
                        await EvaluateAsync(db, field, op, value);
                    } catch (Npgsql.PostgresException error) when (error.SqlState is not
                        (Npgsql.PostgresErrorCodes.UndefinedColumn or Npgsql.PostgresErrorCodes.UndefinedTable)) {
                        // A value that does not suit the field is the editor's concern, not the schema's.
                    } catch (InvalidOperationException) {
                        // The same, refused before it reached the database.
                    }
                }
            }
        }
    }

    private static Task<IReadOnlyList<CollectionRuleMatch>> EvaluateAsync(
        PrismediaDbContext db,
        CollectionRuleField field,
        CollectionRuleOperator op,
        object? value) {
        var rules = new CollectionRuleGroup {
            Operator = CollectionRuleGroupOperator.And.ToCode(),
            Children = [
                new CollectionRuleCondition {
                    Field = field.ToCode(),
                    Operator = op.ToCode(),
                    Value = value is null ? null : JsonSerializer.SerializeToElement(value, value.GetType())
                }
            ]
        };
        var engine = new CollectionRuleEngine(db, new EfEntityLibraryVisibilityFilter(db, TestUserContext.Admin()));
        return engine.EvaluateAsync(
            JsonSerializer.Serialize<CollectionRuleNode>(rules),
            TestUserContext.UserId,
            CancellationToken.None);
    }

    private static void AddUser(PrismediaDbContext db, Guid id, string name) =>
        db.Users.Add(new UserRow {
            Id = id,
            Username = name,
            NormalizedUsername = name,
            DisplayName = name,
            Role = UserRole.Admin,
            Enabled = true,
            CreatedAt = Added,
            UpdatedAt = Added
        });

    private static void AddPhoto(
        PrismediaDbContext db,
        string title,
        DateTime? takenAt,
        string? make,
        string? model,
        int? rating = null,
        bool favorite = false,
        PhotoDateSource? dateSource = null) {
        var id = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = id,
            KindCode = EntityKind.Image.ToCode(),
            Title = title,
            CreatedAt = Added,
            UpdatedAt = Added
        });
        db.ImageDetails.Add(new ImageDetailRow {
            EntityId = id,
            TakenAtLocal = takenAt,
            DateSource = dateSource,
            CameraMake = make,
            CameraModel = model,
            ReadAt = Added
        });
        if (rating is not null || favorite) {
            db.UserEntityStates.Add(new UserEntityStateRow {
                UserId = TestUserContext.UserId,
                EntityId = id,
                RatingValue = rating,
                IsFavorite = favorite,
                UpdatedAt = Added
            });
        }
        // Another person's opinion never decides what belongs in this collection.
        db.UserEntityStates.Add(new UserEntityStateRow {
            UserId = SomeoneElse,
            EntityId = id,
            RatingValue = 5,
            IsFavorite = true,
            UpdatedAt = Added
        });
    }
}
