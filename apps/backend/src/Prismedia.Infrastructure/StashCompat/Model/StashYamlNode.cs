using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace Prismedia.Infrastructure.StashCompat.Model;

/// <summary>
/// Lightweight dynamic view over a parsed Stash scraper YAML document.
/// Stash community scrapers mix shapes freely — a capability may be a single
/// action map or a list of URL-keyed maps, and selector fields may be a bare
/// string or an object with a <c>selector</c> plus a <c>postProcess</c> pipeline.
/// Navigating a normalized node graph (rather than a rigid POCO) mirrors the
/// reference TypeScript engine and tolerates this variance without binding errors.
/// </summary>
public sealed class StashYamlNode {
    private readonly object? _value;

    private StashYamlNode(object? value) {
        _value = value;
    }

    /// <summary>True when this node holds no value (missing key or null scalar).</summary>
    public bool IsMissing => _value is null;

    /// <summary>True when this node is a mapping (YAML object).</summary>
    public bool IsMap => _value is IReadOnlyDictionary<string, object?>;

    /// <summary>True when this node is a sequence (YAML list).</summary>
    public bool IsList => _value is IReadOnlyList<object?>;

    /// <summary>The scalar string value, or null when this node is not a scalar.</summary>
    public string? Scalar => _value as string;

    /// <summary>
    /// Parses raw YAML text into a normalized node graph. Scraper definitions and indexes come from
    /// third parties, so invalid input yields a missing node instead of failing the caller.
    /// </summary>
    /// <param name="yaml">Raw YAML scraper definition.</param>
    /// <returns>
    /// The root node; <see cref="IsMissing"/> when the document is empty, malformed, nested too deeply,
    /// or contains a collection that refers to itself.
    /// </returns>
    public static StashYamlNode Parse(string yaml) {
        try {
            var raw = new DeserializerBuilder().Build().Deserialize<object?>(yaml);
            return new StashYamlNode(Normalize(raw, new Dictionary<object, object?>(ReferenceEqualityComparer.Instance)));
        } catch (YamlException) {
            return new StashYamlNode(null);
        }
    }

    /// <summary>
    /// Returns the child node for a key (case-insensitive), or a missing node.
    /// </summary>
    public StashYamlNode this[string key] {
        get {
            if (_value is IReadOnlyDictionary<string, object?> map &&
                map.TryGetValue(key, out var child)) {
                return new StashYamlNode(child);
            }

            return new StashYamlNode(null);
        }
    }

    /// <summary>Enumerates sequence items; empty when this node is not a list.</summary>
    public IEnumerable<StashYamlNode> Items() {
        if (_value is IReadOnlyList<object?> list) {
            foreach (var item in list) {
                yield return new StashYamlNode(item);
            }
        }
    }

    /// <summary>Enumerates mapping entries; empty when this node is not a map.</summary>
    public IEnumerable<KeyValuePair<string, StashYamlNode>> Entries() {
        if (_value is IReadOnlyDictionary<string, object?> map) {
            foreach (var (key, value) in map) {
                yield return new KeyValuePair<string, StashYamlNode>(key, new StashYamlNode(value));
            }
        }
    }

    /// <summary>True when the mapping contains the given key (case-insensitive).</summary>
    public bool HasKey(string key) =>
        _value is IReadOnlyDictionary<string, object?> map && map.ContainsKey(key);

    /// <summary>Returns the scalar string at a key, trimmed, or null.</summary>
    public string? StringAt(string key) {
        var scalar = this[key].Scalar;
        return string.IsNullOrWhiteSpace(scalar) ? null : scalar.Trim();
    }

    /// <summary>
    /// Copies a deserialized value into read-only collections. YAML aliases make one collection reachable
    /// from many places, so each is copied once and reused; a null entry marks one still being copied.
    /// </summary>
    private static object? Normalize(object? value, Dictionary<object, object?> normalized) {
        if (value is not (IDictionary<object, object> or IList<object>)) {
            return value;
        }

        if (normalized.TryGetValue(value, out var existing)) {
            return existing ?? throw new YamlException("A YAML collection cannot contain itself.");
        }

        normalized[value] = null;
        object result;
        if (value is IDictionary<object, object> dictionary) {
            var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, item) in dictionary) {
                map[Convert.ToString(key) ?? string.Empty] = Normalize(item, normalized);
            }

            result = map;
        } else {
            result = ((IList<object>)value).Select(item => Normalize(item, normalized)).ToList();
        }

        normalized[value] = result;
        return result;
    }
}
