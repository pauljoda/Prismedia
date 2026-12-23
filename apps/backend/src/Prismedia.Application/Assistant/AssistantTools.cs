using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>What a tool declares about itself. Policy reads this; the model never sees risk or permission.</summary>
/// <param name="Kind">Tool identity; its code is the call name.</param>
/// <param name="Description">What the tool does, for the model.</param>
/// <param name="Schema">JSON Schema for the arguments.</param>
/// <param name="Risk">What the tool can affect.</param>
/// <param name="AdminOnly">Whether only administrators' runs may call it.</param>
public sealed record AssistantToolDescriptor(
    AssistantToolKind Kind,
    string Description,
    JsonElement Schema,
    AssistantToolRisk Risk,
    bool AdminOnly);

/// <summary>Everything a tool may know about the run calling it.</summary>
public sealed class AssistantToolContext(
    Guid runId,
    Guid userId,
    AssistantRunAuthority authority,
    bool hideNsfw,
    Guid? contextEntityId,
    IReadOnlySet<AssistantEgressCategory> egress) {
    private readonly List<AssistantEvidenceView> _evidence = [];
    private readonly List<AssistantProposalView> _proposals = [];
    internal IReadOnlyList<AssistantAttachment> Attachments { get; init; } = [];
    private int _nextRef;

    /// <summary>Run being executed.</summary>
    public Guid RunId { get; } = runId;

    public Guid UserId { get; } = userId;

    /// <summary>Authority fixed when the run started.</summary>
    public AssistantRunAuthority Authority { get; } = authority;

    /// <summary>Whether adult content must be excluded.</summary>
    public bool HideNsfw { get; } = hideNsfw;

    /// <summary>The Entity the person was viewing, if they kept the context chip.</summary>
    public Guid? ContextEntityId { get; } = contextEntityId;

    /// <summary>Data categories the model provider may receive. Empty when no model is involved.</summary>
    public IReadOnlySet<AssistantEgressCategory> Egress { get; } = egress;

    /// <summary>Earlier runs of this conversation, most recent first. Never provided by the model.</summary>
    internal IReadOnlyList<Guid> PriorRuns { get; set; } = [];

    /// <summary>Reports are numbered within one run. Earlier runs never authorize a request.</summary>
    internal List<AssistantSeriesReport> SeriesReports { get; } = [];

    /// <summary>Evidence recorded so far, in order.</summary>
    public IReadOnlyList<AssistantEvidenceView> Evidence => _evidence;

    /// <summary>Records evidence and returns it with its run-local reference such as <c>e3</c>.</summary>
    public AssistantEvidenceView Record(AssistantEvidenceView evidence) {
        var recorded = evidence with { Ref = $"e{++_nextRef}" };
        _evidence.Add(recorded);
        return recorded;
    }

    /// <summary>Whether a reference names evidence recorded in this run.</summary>
    public IReadOnlyList<AssistantProposalView> Proposals => _proposals;

    public void Proposed(AssistantProposalView proposal) => _proposals.Add(proposal);

    internal void ContinueNumbering(int count) => _nextRef = count;

    public bool IsRecorded(string reference) => _evidence.Any(item => item.Ref == reference);

    /// <summary>
    /// Text a tool may show the model for a quoted excerpt: the excerpt when the provider may receive
    /// transcript excerpts, otherwise a marker that it was withheld.
    /// </summary>
    public string Excerpt(string text) => Egress.Contains(AssistantEgressCategory.TranscriptExcerpts)
        ? text
        : "[dialogue withheld: transcript excerpts are not shared with this model provider]";
}

/// <summary>A tool's result.</summary>
/// <param name="ModelText">Observation for the model, citing evidence by reference. Treated as untrusted when sent.</param>
/// <param name="Output">Structured result for clients.</param>
/// <param name="Error">Set when the call failed; the model sees it and may try something else.</param>
public sealed record AssistantToolOutcome(string ModelText, JsonElement Output, string? Error = null, IReadOnlyList<Guid>? TitleIds = null) {
    /// <summary>A failed call.</summary>
    public static AssistantToolOutcome Failed(string error) =>
        new(error, JsonSerializer.SerializeToElement(new { error }, AssistantJson.Options), error);
}

/// <summary>A tool the assistant may call. Implementations call Application use cases only.</summary>
public interface IAssistantTool {
    /// <summary>Identity, schema and risk.</summary>
    AssistantToolDescriptor Descriptor { get; }

    /// <summary>Validates <paramref name="arguments"/> and runs the tool under the run's user scope.</summary>
    Task<AssistantToolOutcome> InvokeAsync(JsonElement arguments, AssistantToolContext context, CancellationToken cancellationToken);
}

/// <summary>Serializer settings for tool arguments, results and event payloads.</summary>
public static class AssistantJson {
    /// <summary>Web defaults with string enums disallowed and unknown members ignored.</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web) {
        TypeInfoResolver = JsonSerializerOptions.Default.TypeInfoResolver,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Undoes a common slip of smaller models: top-level values sent as JSON text, such as
    /// <c>"terms": "[\"a\", \"b\"]"</c> or <c>"limit": "null"</c>. Text that is not an array, object
    /// or <c>null</c> is left alone, so ordinary string arguments never change.
    /// </summary>
    /// <param name="arguments">The model's argument object.</param>
    /// <returns>The arguments with such values parsed.</returns>
    public static JsonElement Repair(JsonElement arguments) {
        if (arguments.ValueKind != JsonValueKind.Object) return arguments;
        var repaired = new JsonObject();
        var changed = false;
        foreach (var property in arguments.EnumerateObject()) {
            var value = property.Value;
            if (value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 } text) {
                if (text == "null") {
                    changed = true;
                    continue;
                }
                if (text[0] is '[' or '{' && TryParse(text) is { } parsed) {
                    repaired[property.Name] = parsed;
                    changed = true;
                    continue;
                }
            }
            repaired[property.Name] = JsonNode.Parse(value.GetRawText());
        }
        return changed ? JsonSerializer.SerializeToElement(repaired) : arguments;
    }

    private static JsonNode? TryParse(string text) {
        try {
            return JsonNode.Parse(text);
        } catch (JsonException) {
            return null;
        }
    }
}

/// <summary>
/// Base class for tools with typed arguments. The JSON Schema is generated from the argument record,
/// including <see cref="DescriptionAttribute"/> text, so schema and validation never drift apart.
/// </summary>
/// <typeparam name="TArgs">Argument record.</typeparam>
public abstract class AssistantTool<TArgs> : IAssistantTool where TArgs : class {
    private AssistantToolDescriptor? _descriptor;

    /// <summary>Tool identity.</summary>
    protected abstract AssistantToolKind Kind { get; }

    /// <summary>What the tool does, for the model.</summary>
    protected abstract string Description { get; }

    /// <summary>What the tool can affect.</summary>
    protected abstract AssistantToolRisk Risk { get; }

    /// <summary>Whether only administrators' runs may call it.</summary>
    protected virtual bool AdminOnly => false;

    /// <inheritdoc />
    public AssistantToolDescriptor Descriptor => _descriptor ??= new(Kind, Description, SchemaFor(typeof(TArgs)), Risk, AdminOnly);

    /// <inheritdoc />
    public async Task<AssistantToolOutcome> InvokeAsync(JsonElement arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var (missing, ignored) = Check(arguments);
        if (missing is not null) return AssistantToolOutcome.Failed(missing);
        TArgs? parsed;
        try {
            parsed = arguments.ValueKind == JsonValueKind.Object ? AssistantJson.Repair(arguments).Deserialize<TArgs>(AssistantJson.Options) : null;
        } catch (JsonException exception) {
            return AssistantToolOutcome.Failed($"Invalid arguments: {exception.Message}");
        }
        if (parsed is null) return AssistantToolOutcome.Failed("Arguments must be a JSON object.");
        var outcome = await RunAsync(parsed, context, cancellationToken);
        return ignored is null || outcome.Error is not null ? outcome : outcome with { ModelText = $"{ignored} It had no effect on this result:\n{outcome.ModelText}" };
    }

    /// <summary>
    /// Compares the arguments with the schema. Without this a misspelled id would read as "no such item", and a
    /// misspelled filter would look as if it had been applied.
    /// </summary>
    /// <returns>What is missing, which stops the call, and what was ignored, which the model learns with the result.</returns>
    private (string? Missing, string? Ignored) Check(JsonElement arguments) {
        if (arguments.ValueKind != JsonValueKind.Object || !Descriptor.Schema.TryGetProperty("properties", out var properties)) return default;
        var known = properties.EnumerateObject().Select(property => property.Name).ToArray();
        var given = arguments.EnumerateObject().Select(property => property.Name).ToArray();
        var unknown = given.Except(known, StringComparer.OrdinalIgnoreCase).ToArray();
        var ignored = unknown.Length > 0 ? $"There is no argument {string.Join(", ", unknown)}. The arguments are {string.Join(", ", known)}." : null;
        var missing = Descriptor.Schema.TryGetProperty("required", out var required)
            ? required.EnumerateArray().Select(name => name.GetString()!).Except(given, StringComparer.OrdinalIgnoreCase).ToArray() : [];
        return (missing.Length > 0 ? $"Missing argument {string.Join(", ", missing)}. {ignored}".TrimEnd() : null, ignored);
    }

    /// <summary>Runs the tool with validated arguments.</summary>
    protected abstract Task<AssistantToolOutcome> RunAsync(TArgs arguments, AssistantToolContext context, CancellationToken cancellationToken);

    /// <summary>Serializes a structured result for clients.</summary>
    protected static JsonElement Output<T>(T value) => JsonSerializer.SerializeToElement(value, AssistantJson.Options);

    private static JsonElement SchemaFor(Type type) {
        var exporter = new JsonSchemaExporterOptions {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = (context, schema) => {
                var description = context.PropertyInfo?.AttributeProvider?.GetCustomAttributes(typeof(DescriptionAttribute), false)
                    .OfType<DescriptionAttribute>().FirstOrDefault()?.Description;
                if (description is not null && schema is JsonObject node) node["description"] = description;
                return schema;
            }
        };
        return JsonSerializer.SerializeToElement(AssistantJson.Options.GetJsonSchemaAsNode(type, exporter), AssistantJson.Options);
    }
}

/// <summary>Finds registered tools by call name.</summary>
public sealed class AssistantToolRegistry(IEnumerable<IAssistantTool> tools) {
    private readonly Dictionary<string, IAssistantTool> _byName = tools.ToDictionary(tool => tool.Descriptor.Kind.ToCode(), StringComparer.Ordinal);

    /// <summary>All registered tools.</summary>
    public IReadOnlyCollection<IAssistantTool> All => _byName.Values;

    /// <summary>Returns the tool with call name <paramref name="name"/>, if registered.</summary>
    public IAssistantTool? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>Tools a run may be offered: everything its authority does not outright refuse.</summary>
    public IReadOnlyList<IAssistantTool> OfferedTo(AssistantRunAuthority authority) => _byName.Values
        .Where(tool => AssistantToolPolicy.Decide(tool.Descriptor.Risk, tool.Descriptor.AdminOnly, authority) != AssistantToolDecision.Refuse)
        .OrderBy(tool => tool.Descriptor.Kind)
        .ToArray();
}
