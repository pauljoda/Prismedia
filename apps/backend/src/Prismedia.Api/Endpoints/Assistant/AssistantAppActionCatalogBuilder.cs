using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Prismedia.Api.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Prismedia.Api.Endpoints.Assistant;

/// <summary>
/// Builds the assistant's catalog of app commands from the API's own endpoint table, so every
/// command the app has is reachable and none is described twice. Sign-in, setup and the assistant's
/// own endpoints are left out, as are reads that return files or streams rather than JSON and
/// commands that take file uploads.
/// </summary>
internal sealed partial class AssistantAppActionCatalogBuilder(EndpointDataSource endpoints, IOptions<JsonOptions> json) {
    private const string ApiPrefix = "/api/";
    private const string JsonContentType = "application/json";
    private const string MultipartContentType = "multipart/form-data";

    // prism-vocab: external — HTTP method names.
    private static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE"];

    private static readonly string[] ExcludedPrefixes = ["/api/auth", "/api/setup", "/api/assistant", "/api/_codegen", "/api/health"];

    private static readonly Type[] RequestServices = [typeof(HttpContext), typeof(HttpRequest), typeof(HttpResponse), typeof(CancellationToken), typeof(ClaimsPrincipal)];

    private readonly Lazy<AssistantAppActionCatalog> _catalog = new(() => Build(endpoints, json.Value.SerializerOptions));

    /// <summary>The catalog, built once per process.</summary>
    public AssistantAppActionCatalog Catalog => _catalog.Value;

    private static AssistantAppActionCatalog Build(EndpointDataSource endpoints, JsonSerializerOptions options) {
        var actions = new List<AssistantAppAction>();
        foreach (var endpoint in endpoints.Endpoints.OfType<RouteEndpoint>()) {
            var raw = endpoint.RoutePattern.RawText ?? string.Empty;
            if (!raw.StartsWith('/')) raw = "/" + raw;
            if (!raw.StartsWith(ApiPrefix, StringComparison.OrdinalIgnoreCase) ||
                ExcludedPrefixes.Any(prefix => raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ||
                endpoint.Metadata.GetMetadata<ExcludeFromAssistantCatalog>() is not null ||
                endpoint.RoutePattern.Parameters.Any(parameter => parameter.IsCatchAll)) {
                continue;
            }
            if (endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName is not { } name) continue;
            var method = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods
                .FirstOrDefault(candidate => Methods.Contains(candidate, StringComparer.OrdinalIgnoreCase))?.ToUpperInvariant();
            if (method is null) continue;
            var accepts = endpoint.Metadata.GetMetadata<IAcceptsMetadata>();
            if (accepts?.ContentTypes.Any(type => type.StartsWith(MultipartContentType, StringComparison.OrdinalIgnoreCase)) == true) continue;
            if (method == Methods[0] && !ProducesJson(endpoint)) continue;

            var routeNames = endpoint.RoutePattern.Parameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var parameters = endpoint.RoutePattern.Parameters
                .Select(parameter => new AssistantAppActionParameter(parameter.Name, AssistantAppParameterLocation.Route.ToCode(),
                    RouteType(parameter.ParameterPolicies.Select(policy => policy.Content ?? string.Empty)), true, null))
                .ToList();
            var bodyType = accepts?.RequestType;
            if (endpoint.Metadata.OfType<MethodInfo>().FirstOrDefault() is { } handler) {
                parameters.AddRange(QueryParameters(handler, routeNames, bodyType));
            }

            actions.Add(new AssistantAppAction(
                name,
                method,
                RouteParameter().Replace(raw, "{$1}"),
                endpoint.Metadata.GetMetadata<IEndpointSummaryMetadata>()?.Summary ?? name,
                endpoint.Metadata.GetMetadata<ITagsMetadata>()?.Tags.FirstOrDefault(),
                endpoint.Metadata.GetMetadata<AdminOnlyEndpointMetadata>() is not null,
                endpoint.Metadata.GetMetadata<RequestPermissionEndpointMetadata>() is not null,
                parameters,
                bodyType is null ? null : Schema(bodyType, options),
                method == Methods[0] || endpoint.Metadata.GetMetadata<LookupEndpointMetadata>() is not null));
        }
        return new AssistantAppActionCatalog(actions.OrderBy(action => action.Route, StringComparer.Ordinal).ThenBy(action => action.Method, StringComparer.Ordinal).ToArray());
    }

    private static bool ProducesJson(RouteEndpoint endpoint) => endpoint.Metadata.OfType<IProducesResponseTypeMetadata>()
        .Any(produces => produces.StatusCode is >= 200 and < 300 && produces.Type is not null && produces.Type != typeof(void) &&
            (!produces.ContentTypes.Any() || produces.ContentTypes.Any(type => type.StartsWith(JsonContentType, StringComparison.OrdinalIgnoreCase))));

    private static IEnumerable<AssistantAppActionParameter> QueryParameters(MethodInfo handler, HashSet<string> routeNames, Type? bodyType) {
        var nullability = new NullabilityInfoContext();
        foreach (var parameter in handler.GetParameters()) {
            if (parameter.GetCustomAttribute<AsParametersAttribute>() is not null) {
                foreach (var property in parameter.ParameterType.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.CanWrite)) {
                    if (routeNames.Contains(property.Name) || !IsSimple(property.PropertyType)) continue;
                    var name = property.GetCustomAttribute<FromQueryAttribute>()?.Name ?? property.Name;
                    yield return Query(name, property.PropertyType, Nullable(nullability.Create(property)));
                }
                continue;
            }
            if (parameter.Name is not { } parameterName || routeNames.Contains(parameterName) || parameter.ParameterType == bodyType ||
                RequestServices.Contains(parameter.ParameterType) || parameter.GetCustomAttribute<FromServicesAttribute>() is not null ||
                parameter.GetCustomAttribute<FromHeaderAttribute>() is not null || parameter.GetCustomAttribute<FromBodyAttribute>() is not null ||
                !IsSimple(parameter.ParameterType)) {
                continue;
            }
            var queryName = parameter.GetCustomAttribute<FromQueryAttribute>()?.Name ?? parameterName;
            yield return Query(queryName, parameter.ParameterType, Nullable(nullability.Create(parameter)) || parameter.HasDefaultValue);
        }
    }

    private static AssistantAppActionParameter Query(string name, Type type, bool optional) {
        var underlying = System.Nullable.GetUnderlyingType(type) ?? type;
        IReadOnlyList<string>? values = CodecRegistry.TryGet(underlying, out var codec) && codec is not null ? codec.Codes.ToArray() : null;
        return new AssistantAppActionParameter(name, AssistantAppParameterLocation.Query.ToCode(), JsonType(underlying), !optional, values);
    }

    private static bool Nullable(NullabilityInfo info) => info.ReadState == NullabilityState.Nullable;

    private static bool IsSimple(Type type) {
        var underlying = System.Nullable.GetUnderlyingType(type) ?? type;
        return underlying.IsPrimitive || underlying.IsEnum || underlying == typeof(string) || underlying == typeof(Guid) ||
            underlying == typeof(decimal) || underlying == typeof(DateTimeOffset) || underlying == typeof(DateTime) || underlying == typeof(DateOnly);
    }

    private static string JsonType(Type type) =>
        type == typeof(bool) ? "boolean"
        : type == typeof(int) || type == typeof(long) || type == typeof(short) ? "integer"
        : type == typeof(double) || type == typeof(float) || type == typeof(decimal) ? "number"
        : "string";

    private static string RouteType(IEnumerable<string> constraints) =>
        constraints.Any(constraint => constraint.StartsWith("int", StringComparison.OrdinalIgnoreCase) || constraint.StartsWith("long", StringComparison.OrdinalIgnoreCase))
            ? "integer"
            : "string";

    private static JsonElement Schema(Type type, JsonSerializerOptions options) {
        var exporter = new JsonSchemaExporterOptions {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = (context, schema) => {
                var nodeType = System.Nullable.GetUnderlyingType(context.TypeInfo.Type) ?? context.TypeInfo.Type;
                if (CodecRegistry.TryGet(nodeType, out var codec) && codec is not null) {
                    return new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(codec.Codes.Select(code => (JsonNode)JsonValue.Create(code)!).ToArray()) };
                }
                return schema;
            }
        };
        var readOnly = new JsonSerializerOptions(options);
        readOnly.MakeReadOnly(populateMissingResolver: true);
        return JsonSerializer.SerializeToElement(readOnly.GetJsonSchemaAsNode(type, exporter));
    }

    [GeneratedRegex(@"\{\*?([A-Za-z0-9_]+)(?::[^}]*)?\??\}")]
    private static partial Regex RouteParameter();
}
