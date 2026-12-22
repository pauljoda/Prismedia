using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>Response to one read through the app's own commands.</summary>
/// <param name="StatusCode">HTTP status.</param>
/// <param name="Body">Response body text.</param>
public sealed record AssistantAppReadResult(int StatusCode, string Body);

/// <summary>
/// The app's own commands, reached as the person a run acts for. Reads run during the run; changes
/// never go through here, they become proposals the person approves.
/// </summary>
public interface IAssistantAppGateway {
    /// <summary>Every command the assistant may look up.</summary>
    Task<IReadOnlyList<AssistantAppAction>> CatalogAsync(CancellationToken cancellationToken);

    /// <summary>Runs a read-only command as the run's person.</summary>
    /// <param name="action">Command from the catalog. It must be read-only.</param>
    /// <param name="pathAndQuery">Resolved path and query string.</param>
    /// <param name="body">JSON request body, for lookups that take one.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<AssistantAppReadResult> ReadAsync(AssistantAppAction action, string pathAndQuery, JsonElement? body, CancellationToken cancellationToken);

    /// <summary>Ends the run's access. Called once the run finishes.</summary>
    Task ReleaseAsync(CancellationToken cancellationToken);
}

/// <summary>Search, path building and output shaping for app commands.</summary>
public static partial class AssistantAppActions {
    /// <summary>Most characters of a read response the model sees.</summary>
    public const int MaxReadCharacters = 12_000;

    /// <summary>The query parameter that hides adult content.</summary>
    private const string HideNsfwParameter = "hideNsfw";
    private const string ShowNsfwParameter = "showNsfw";

    /// <summary>True when a person with <paramref name="authority"/> may use <paramref name="action"/>.</summary>
    public static bool IsAvailable(AssistantAppAction action, AssistantRunAuthority authority) =>
        (!action.AdminOnly || authority.IsAdmin) &&
        (!action.NeedsRequestPermission || authority.IsAdmin || authority.CanRequestContent);

    /// <summary>Ranks <paramref name="actions"/> by how many words of <paramref name="query"/> they mention.</summary>
    public static IReadOnlyList<AssistantAppAction> Search(IEnumerable<AssistantAppAction> actions, string query, int limit) {
        var words = Words(query).Where(word => word.Length > 1 && !StopWords.Contains(word)).Distinct().ToArray();
        if (words.Length == 0) return [];
        // "Set", "turn on", "delete" and the like ask for a change, so writes rank ahead of reads.
        var wantsChange = words.Any(ChangeWords.Contains);
        return actions
            .Select(action => (action, score: Score(action, words)))
            .Where(item => item.score > 0)
            .OrderByDescending(item => item.score)
            .ThenBy(item => item.action.ReadOnly == wantsChange ? 1 : 0)
            .ThenBy(item => item.action.Id, StringComparer.Ordinal)
            .Take(limit)
            .Select(item => item.action)
            .ToArray();
    }

    /// <summary>One line describing an action for the model.</summary>
    public static string Line(AssistantAppAction action) =>
        $"{action.Id}: {action.Method} {action.Route} — {action.Summary} [{(action.ReadOnly ? "read" : "change")}]{(action.AdminOnly ? " (admin)" : string.Empty)}";

    /// <summary>
    /// Resolves an action's path from the model's values. Route values are required; unknown query
    /// names are dropped. When <paramref name="hideNsfw"/> is set, adult content stays hidden
    /// whatever the model asked for.
    /// </summary>
    public static (string? Path, string? Error) BuildPath(
        AssistantAppAction action,
        IReadOnlyDictionary<string, JsonElement>? routeValues,
        IReadOnlyDictionary<string, JsonElement>? query,
        bool hideNsfw) {
        var path = action.Route;
        foreach (var parameter in action.Parameters.Where(item => item.Location == AssistantAppParameterLocation.Route.ToCode())) {
            if (Find(routeValues, parameter.Name) is not { Length: > 0 } value) return (null, $"Give a value for {parameter.Name}.");
            if (value is "." or "..") return (null, $"Give a valid path segment for {parameter.Name}.");
            path = path.Replace("{" + parameter.Name + "}", Uri.EscapeDataString(value), StringComparison.Ordinal);
        }
        var pairs = new List<string>();
        foreach (var parameter in action.Parameters.Where(item => item.Location == AssistantAppParameterLocation.Query.ToCode())) {
            var value = Find(query, parameter.Name);
            if (string.Equals(parameter.Name, HideNsfwParameter, StringComparison.OrdinalIgnoreCase) && hideNsfw) value = "true";
            if (string.Equals(parameter.Name, ShowNsfwParameter, StringComparison.OrdinalIgnoreCase) && hideNsfw) value = "false";
            if (value is null) {
                if (parameter.Required) return (null, $"Give a value for {parameter.Name}.");
                continue;
            }
            pairs.Add($"{Uri.EscapeDataString(parameter.Name)}={Uri.EscapeDataString(value)}");
        }
        return (pairs.Count == 0 ? path : $"{path}?{string.Join('&', pairs)}", null);
    }

    /// <summary>
    /// Applies the run's adult-content limit to a lookup body. Lookups that take the limit in their body
    /// would otherwise accept whatever the model asked for.
    /// </summary>
    public static JsonElement? LimitBody(JsonElement? body, bool hideNsfw) {
        if (!hideNsfw || body is not { ValueKind: JsonValueKind.Object } given) return body;
        var limited = JsonObject.Create(given)!;
        foreach (var name in limited.Select(property => property.Key).ToArray()) {
            if (string.Equals(name, HideNsfwParameter, StringComparison.OrdinalIgnoreCase)) limited[name] = true;
            if (string.Equals(name, ShowNsfwParameter, StringComparison.OrdinalIgnoreCase)) limited[name] = false;
        }
        return JsonSerializer.SerializeToElement(limited);
    }

    /// <summary>
    /// Prepares a response for the model: credentials and secrets are blanked, and long responses
    /// are cut with a note saying so.
    /// </summary>
    public static string Shape(string body) {
        string text;
        try {
            var node = JsonNode.Parse(body);
            Redact(node);
            text = node?.ToJsonString() ?? string.Empty;
        } catch (JsonException) {
            return "The app returned a non-JSON response. Its contents were withheld.";
        }
        return text.Length <= MaxReadCharacters
            ? text
            : text[..MaxReadCharacters] + "\n[cut: the response was longer. Narrow it with query parameters such as limit or a search term.]";
    }

    /// <summary>Describes one action's parameters and body for the model.</summary>
    public static string Describe(AssistantAppAction action) {
        var text = new StringBuilder(Line(action));
        foreach (var parameter in action.Parameters) {
            text.Append(CultureInfo.InvariantCulture, $"\n- {parameter.Location} {parameter.Name}: {parameter.Type}{(parameter.Required ? ", required" : string.Empty)}");
            if (parameter.Values is { Count: > 0 } values) text.Append(CultureInfo.InvariantCulture, $" (one of {string.Join(", ", values)})");
        }
        if (action.BodySchema is { } schema) {
            var json = schema.GetRawText();
            text.Append("\nBody JSON schema: ").Append(json.Length > 6000 ? json[..6000] + " [cut]" : json);
        }
        return text.ToString();
    }

    private static string? Find(IReadOnlyDictionary<string, JsonElement>? values, string name) {
        if (values is null) return null;
        foreach (var (key, value) in values) {
            if (!string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) continue;
            return value.ValueKind switch {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => value.GetRawText()
            };
        }
        return null;
    }

    private static int Score(AssistantAppAction action, IReadOnlyList<string> words) {
        var haystack = Words($"{action.Method} {action.Id} {action.Summary} {action.Route} {action.Area}").ToArray();
        var score = 0;
        foreach (var word in words) {
            if (haystack.Any(candidate => candidate == word)) score += 3;
            else if (haystack.Any(candidate => candidate.StartsWith(word, StringComparison.Ordinal) || word.StartsWith(candidate, StringComparison.Ordinal) && candidate.Length > 3)) score += 1;
        }
        return score;
    }

    /// <summary>Words every route or request shares, which say nothing about the action.</summary>
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal) {
        "api", "the", "a", "an", "to", "of", "my", "me", "and", "for", "in", "on", "it", "is", "all",
    };

    /// <summary>Words that ask for a change rather than a read.</summary>
    private static readonly HashSet<string> ChangeWords = new(StringComparer.Ordinal) {
        "set", "change", "turn", "enable", "disable", "update", "edit", "rename", "switch", "make", "add", "remove",
        "delete", "create", "start", "stop", "run", "cancel", "clear", "reset", "put", "patch", "post",
    };

    /// <summary>Splits text into lower-case words, including the parts of camelCase and kebab-case names.</summary>
    internal static IEnumerable<string> Words(string text) =>
        WordPattern().Matches(CamelBoundary().Replace(text, "$1 $2")).Select(match => match.Value.ToLowerInvariant());

    private static void Redact(JsonNode? node) {
        switch (node) {
            case JsonObject item:
                foreach (var property in item.ToArray()) {
                    if (SecretName().IsMatch(property.Key) && property.Value?.GetValueKind() is JsonValueKind.String or JsonValueKind.Array or JsonValueKind.Object) {
                        item[property.Key] = "[redacted]";
                    } else {
                        Redact(property.Value);
                    }
                }
                break;
            case JsonArray list:
                foreach (var child in list) Redact(child);
                break;
        }
    }

    [GeneratedRegex("[A-Za-z0-9]+")]
    private static partial Regex WordPattern();

    [GeneratedRegex("([a-z0-9])([A-Z])")]
    private static partial Regex CamelBoundary();

    [GeneratedRegex("password|secret|api[-_]?key|token|credential|cookie|authorization|passphrase|paths?$|^directory$|^directories$", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();
}
