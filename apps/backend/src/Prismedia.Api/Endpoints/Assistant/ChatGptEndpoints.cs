using Prismedia.Api.Security;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Endpoints.Assistant;

internal static class ChatGptEndpoints {
    // Cross-site callbacks have no Prismedia identity. Consume the state and redirect to the original
    // origin with an opaque receipt. Only its authenticated initiating session can exchange it.
    internal static void UseLoopbackCallback(WebApplication app) => app.Use(async (context, next) => {
        var request = context.Request;
        if (request.Path != IChatGptConnection.Callback) {
            await next();
            return;
        }
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        if (HttpMethods.IsGet(request.Method) && !request.IsHttps && request.Host.Host == "127.0.0.1") {
            var query = request.Query;
            // prism-vocab: external
            var target = context.RequestServices.GetRequiredService<IChatGptConnection>().Receive(
                query["state"].ToString(), query["code"].FirstOrDefault(), query["client_id"].FirstOrDefault(),
                query.ContainsKey("error"), request.Host.Port ?? 80);
            if (target != null) {
                context.Response.Redirect(target.AbsoluteUri);
                return;
            }
        }
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync("ChatGPT sign-in expired or was already used. Return to Prismedia settings to try again.");
    });

    internal static void MapChatGpt(this RouteGroupBuilder group) {
        var plan = group.MapGroup("/chatgpt").RequireAdmin();
        plan.AddEndpointFilter(async (context, next) => {
            context.HttpContext.Response.Headers.CacheControl = "private, no-store";
            try { return await next(context); }
            catch (AssistantRunException e) { return Invalid(e.Message); }
            catch (Exception e) when (e is HttpRequestException or IOException or System.Text.Json.JsonException or
                KeyNotFoundException or InvalidOperationException or OperationCanceledException or Microsoft.IdentityModel.Tokens.SecurityTokenException) {
                return Invalid("Couldn’t verify ChatGPT access. Check the connection and local credential storage, then try again.");
            }
        });
        plan.MapGet("/", async (IChatGptConnection account, CancellationToken token) => Results.Ok(await account.ListAsync(token)))
            .WithName("ListChatGptAccounts").Produces<IReadOnlyList<ChatGptAccount>>();
        plan.MapPost("/start", async (ChatGptStart request, HttpContext http, IChatGptConnection account, CancellationToken token) => {
            return Results.Ok(await account.StartAsync(request, BrowserOrigin(http.Request), token));
        }).WithName("StartChatGptConnection").Produces<ChatGptAuthorization>().Produces<ApiProblem>(400);
        plan.MapPost("/finish", async (ChatGptFinish request, HttpContext http, IChatGptConnection account, CancellationToken token) =>
            Results.Ok(await account.FinishAsync(request, token, BrowserOrigin(http.Request))))
            .WithName("FinishChatGptConnection").Produces<ChatGptResult>().Produces<ApiProblem>(400);
        plan.MapPut("/{id:guid}", async (Guid id, ChatGptPermissions request, bool resume, IChatGptConnection account, CancellationToken token) =>
            Results.Ok(await account.UpdateAsync(id, request, resume, token)))
            .WithName("UpdateChatGptConnection").Produces<ChatGptResult>().Produces<ApiProblem>(400);
        plan.MapDelete("/{id:guid}", async (Guid id, IChatGptConnection account, CancellationToken token) =>
            Results.Ok(await account.DisconnectAsync(id, token)))
            .WithName("DisconnectChatGpt").Produces<ChatGptResult>().Produces<ApiProblem>(400);
    }

    // A TLS-terminating proxy preserves Host. Cross-check the browser's Origin rather than
    // letting forwarded headers choose an arbitrary redirect destination.
    private static Uri BrowserOrigin(HttpRequest request) {
        var origin = request.Headers.Origin.ToString();
        var externalTls = request.Headers["X-Forwarded-Proto"].ToString().Equals("https", StringComparison.OrdinalIgnoreCase)
            && origin.Length > 0;
        var scheme = request.IsHttps || externalTls ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
        if (!Uri.TryCreate($"{scheme}://{request.Host}/", UriKind.Absolute, out var site) ||
            origin.Length > 0 && !origin.Equals(site.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            throw new AssistantRunException("Start sign-in from this server’s Assistant settings.");
        return site;
    }

    private static IResult Invalid(string message) => Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, message));
}
