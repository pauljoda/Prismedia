using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;

namespace Prismedia.Application.Tests.Entities;

/// <summary>Exercise the wire limits before any database access, including malformed null arrays.</summary>
public sealed class BulkEditValidationTests {
    [Fact]
    public void PreviewRejectsEmptyContradictoryAndOversizedSelections() {
        var ids = Enumerable.Range(0, 200).Select(_ => Guid.NewGuid()).ToArray();
        var tags = Enumerable.Range(0, 200).Select(_ => Guid.NewGuid()).ToArray();
        var valid = new PreviewBulkEditRequest(ids, tags, [], false);
        Assert.True(BulkEditValidation.IsValid(valid));
        Assert.True(BulkEditValidation.IsValid(valid with { AddTagIds = [], MarkOrganized = true }));
        Assert.False(BulkEditValidation.IsValid(valid with { EntityIds = null! }));
        Assert.False(BulkEditValidation.IsValid(valid with { EntityIds = [] }));
        Assert.False(BulkEditValidation.IsValid(valid with { EntityIds = [ids[0], ids[0]] }));
        Assert.False(BulkEditValidation.IsValid(valid with { EntityIds = [.. ids, Guid.NewGuid()] }));
        Assert.False(BulkEditValidation.IsValid(valid with { AddTagIds = [] }));
        Assert.False(BulkEditValidation.IsValid(valid with { AddTagIds = null! }));
        Assert.False(BulkEditValidation.IsValid(valid with { RemoveTagIds = [Guid.NewGuid()] }));
        Assert.False(BulkEditValidation.IsValid(valid with { AddTagIds = [tags[0]], RemoveTagIds = [tags[0]] }));
    }

    [Fact]
    public void ApplyAndUndoRequireConcreteIdentitiesAndApplyRequiresARevisionAndIntent() {
        var valid = new ApplyBulkEditRequest(Guid.NewGuid(), Guid.NewGuid(), "revision", [], [], true);
        Assert.True(BulkEditValidation.IsValid(valid));
        Assert.False(BulkEditValidation.IsValid(valid with { OperationId = Guid.Empty }));
        Assert.False(BulkEditValidation.IsValid(valid with { EntityId = Guid.Empty }));
        Assert.False(BulkEditValidation.IsValid(valid with { Revision = null! }));
        Assert.False(BulkEditValidation.IsValid(valid with { MarkOrganized = false }));
        Assert.False(BulkEditValidation.IsValid(valid with { RemoveTagIds = [Guid.Empty] }));
        Assert.False(BulkEditValidation.IsValid(new UndoBulkEditRequest(Guid.Empty, valid.EntityId)));
        Assert.False(BulkEditValidation.IsValid(new UndoBulkEditRequest(valid.OperationId, Guid.Empty)));
    }
}
