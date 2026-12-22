using System.Text.Json;
using Prismedia.Application.Assistant;
using Prismedia.Application.Assistant.Tools;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Assistant;

/// <summary>
/// Guards how the assistant reaches the app's own commands: what each person may see, how paths
/// are built from model values, and what of a response reaches the model.
/// </summary>
public sealed class AssistantAppActionsTests {
    private static readonly AssistantAppAction Settings = Action("GetSubtitleSettings", "GET", "/api/settings/subtitles", "Read subtitle settings.", admin: true);
    private static readonly AssistantAppAction Collection = new("DeleteCollection", "DELETE", "/api/collections/{id}", "Delete a collection.", "Collections", false, false,
        [new AssistantAppActionParameter("id", AssistantAppParameterLocation.Route.ToCode(), "string", true, null),
         new AssistantAppActionParameter("hideNsfw", AssistantAppParameterLocation.Query.ToCode(), "boolean", false, null)], null);

    [Fact]
    public void MembersDoNotSeeAdministratorCommands() {
        var member = new AssistantRunAuthority(AssistantAutonomyLevel.Investigate, IsAdmin: false, CanRequestContent: true);

        Assert.False(AssistantAppActions.IsAvailable(Settings, member));
        Assert.True(AssistantAppActions.IsAvailable(Collection, member));
    }

    [Fact]
    public void SearchMatchesWordsInNamesAndSummaries() {
        var found = AssistantAppActions.Search([Collection, Settings], "subtitle settings", 5);

        Assert.Equal(Settings, Assert.Single(found));
    }

    [Fact]
    public void SearchIgnoresSharedRouteWordsAndPutsWritesFirstForChanges() {
        var update = Action("UpdateSubtitleSettings", "PATCH", "/api/settings/subtitles", "Update subtitle settings.", admin: true);

        Assert.Empty(AssistantAppActions.Search([Collection, Settings], "api", 5));
        Assert.Equal(update, AssistantAppActions.Search([Settings, update], "change subtitle settings", 5)[0]);
        Assert.Equal(Settings, AssistantAppActions.Search([Settings, update], "subtitle settings", 5)[0]);
    }

    [Fact]
    public void PathsEscapeValuesNeedRouteValuesAndKeepAdultContentHidden() {
        var routeValues = new Dictionary<string, JsonElement> { ["id"] = JsonSerializer.SerializeToElement("a/b") };
        var query = new Dictionary<string, JsonElement> { ["hideNsfw"] = JsonSerializer.SerializeToElement(false), ["extra"] = JsonSerializer.SerializeToElement(1) };

        var (path, _) = AssistantAppActions.BuildPath(Collection, routeValues, query, hideNsfw: true);
        var (missing, error) = AssistantAppActions.BuildPath(Collection, null, null, hideNsfw: false);

        Assert.Equal("/api/collections/a%2Fb?hideNsfw=true", path);
        var optIn = Collection with { Parameters = [.. Collection.Parameters,
            new AssistantAppActionParameter("showNsfw", AssistantAppParameterLocation.Query.ToCode(), "boolean", false, null)] };
        query["showNsfw"] = JsonSerializer.SerializeToElement(true);
        Assert.EndsWith("showNsfw=false", AssistantAppActions.BuildPath(optIn, routeValues, query, true).Path);
        Assert.Null(missing);
        Assert.NotNull(error);
    }

    [Fact]
    public void AppReadsStayOnTheirRouteAndWithholdPrivateResponses() {
        var values = new Dictionary<string, JsonElement> { ["id"] = JsonSerializer.SerializeToElement("..") };
        Assert.Null(AssistantAppActions.BuildPath(Collection, values, null, false).Path);
        var response = AssistantAppActions.Shape("""{"filePath":"/private/file","credentials":{"data":"private"},"paths":["private"]}""");
        Assert.DoesNotContain("private", response);
        Assert.DoesNotContain("private", AssistantAppActions.Shape("not JSON: private"));
    }

    [Fact]
    public void SecretsAreBlankedBeforeTheModelSeesAResponse() {
        var shaped = AssistantAppActions.Shape("""{"name":"qBittorrent","password":"hunter2","nested":{"apiKey":"k"},"outputTokens":12}""");

        Assert.DoesNotContain("hunter2", shaped);
        Assert.DoesNotContain("\"k\"", shaped);
        Assert.Contains("\"outputTokens\":12", shaped);
    }

    [Fact]
    public async Task LookupsThatPostRunWithoutApprovalAndKeepAdultContentHidden() {
        var lookup = Action("ReviewRequest", "POST", "/api/requests/review", "Look up one title.", admin: false) with {
            ReadOnly = true, BodySchema = JsonSerializer.SerializeToElement(new { type = "object" })
        };
        var app = new RecordingGateway([lookup]);
        var context = new AssistantToolContext(Guid.NewGuid(), Guid.NewGuid(), new AssistantRunAuthority(AssistantAutonomyLevel.Investigate, false, true),
            hideNsfw: true, null, new HashSet<AssistantEgressCategory>());
        var arguments = JsonSerializer.SerializeToElement(new { actionId = lookup.Id, summary = "Look it up", body = new { value = "x", showNsfw = true } });

        var proposed = await new ProposeAppActionTool(app, null!, null!, null!, TimeProvider.System).InvokeAsync(arguments, context, default);
        Assert.NotNull(proposed.Error);
        Assert.Empty(context.Proposals);

        var read = await new ReadAppTool(app).InvokeAsync(arguments, context, default);
        Assert.Null(read.Error);
        Assert.Equal("""{"value":"x","showNsfw":false}""", app.Body);

        var change = new RecordingGateway([lookup with { ReadOnly = false }]);
        Assert.NotNull((await new ReadAppTool(change).InvokeAsync(arguments, context, default)).Error);
        Assert.Null(change.Body);
    }

    private sealed class RecordingGateway(IReadOnlyList<AssistantAppAction> actions) : IAssistantAppGateway {
        public string? Body { get; private set; }
        public Task<IReadOnlyList<AssistantAppAction>> CatalogAsync(CancellationToken cancellationToken) => Task.FromResult(actions);
        public Task<AssistantAppReadResult> ReadAsync(AssistantAppAction action, string pathAndQuery, JsonElement? body, CancellationToken cancellationToken) {
            Body = body?.GetRawText();
            return Task.FromResult(new AssistantAppReadResult(200, "{}"));
        }
        public Task ReleaseAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private static AssistantAppAction Action(string id, string method, string route, string summary, bool admin) =>
        new(id, method, route, summary, "Settings", admin, false, [], null, method == "GET");
}
