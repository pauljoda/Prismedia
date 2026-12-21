using System.Text.Json;
using System.Text.Json.Nodes;
using Prismedia.Api.Security;
using Prismedia.Application.Assistant;
using Prismedia.Application.Assistant.Moments;
using Prismedia.Application.Assistant.ProviderEpisodes;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Endpoints.Assistant;

/// <summary>
/// The assistant's HTTP surface: chat with streamed answers, conversation history, direct moment
/// search, and administrator provider settings. Answers stream as the AI SDK UI message stream.
/// </summary>
internal static class AssistantEndpoints {
    private static readonly TimeSpan StreamWait = TimeSpan.FromSeconds(15);

    private static async Task<IResult> TransferAsync(Func<Task<AssistantUpload>> action) {
        try { return Results.Ok(await action()); }
        catch (AssistantRunException error) { return Results.BadRequest(new ApiProblem(ApiProblemCodes.InvalidUpload, error.Message)); }
        catch (IOException) { return Results.Conflict(); }
    }

    internal static void MapAssistantEndpoints(this IEndpointRouteBuilder routes) {
        var optimization = routes.MapGroup("/api/series-optimization").WithTags("SeriesOptimization").RequireAdmin();
        optimization.MapGet("/", async (SeriesOptimizationService service, ICurrentUserContext user, CancellationToken token, bool showNsfw = false) =>
            Results.Ok(await service.ListAsync(null, !showNsfw || !user.AllowNsfw, token)))
            .WithName("ListSeriesOptimizations").WithSummary("List monitored series and episode optimization progress.")
            .Produces<IReadOnlyList<SeriesOptimizationView>>();
        optimization.MapGet("/{seriesId:guid}", async (Guid seriesId, SeriesOptimizationService service, ICurrentUserContext user,
            CancellationToken token, bool showNsfw = false) =>
            (await service.ListAsync(seriesId, !showNsfw || !user.AllowNsfw, token)).SingleOrDefault() is { } view
                ? Results.Ok(view) : Results.NotFound())
            .WithName("GetSeriesOptimization").WithSummary("Review a series monitoring plan, episode searches, replacements and trash.")
            .Produces<SeriesOptimizationView>().Produces(404);
        optimization.MapPost("/{seriesId:guid}/check", async (Guid seriesId, ISeriesOptimizationStore store,
            IAssistantAvailability access, ICurrentUserContext user, CancellationToken token, bool showNsfw = false) =>
            (await access.ReadAsync(token)).UpgradeReady && await store.CheckNowAsync(seriesId, !showNsfw || !user.AllowNsfw, token)
                ? Results.NoContent() : Results.Conflict())
            .WithName("CheckSeriesOptimization").WithSummary("Queue the next check of an approved series plan.").Produces(204).Produces(409);
        optimization.MapGet("/{seriesId:guid}/assessment", async (Guid seriesId, SeriesAssessmentService assessment,
            IAssistantAvailability access, ICurrentUserContext user, CancellationToken token, int? targetHeight = null,
            bool requestMissing = false, bool includeLowBitrate = false, bool showNsfw = false, bool automatic = false) => {
            if (!await access.EnabledAsync(token)) return Results.NotFound();
            if (targetHeight is not (null or 720 or 1080 or 2160) || includeLowBitrate && targetHeight is null || automatic && targetHeight != null)
                return Results.BadRequest();
            var plan = new SeriesOptimizationRequest(false, requestMissing, targetHeight, null, null, null, false, includeLowBitrate, automatic);
            var preview = await assessment.ReadAsync(seriesId, !showNsfw || !user.AllowNsfw, plan, token);
            return preview is null ? Results.NotFound() : Results.Ok(preview);
        }).WithName("AssessSeriesUpgrade").WithSummary("Preview local episode quality, possible searches, gaps and exclusions without calling a provider.")
            .Produces<SeriesAssessment>().Produces(400).Produces(404);
        optimization.MapPut("/{seriesId:guid}", async (Guid seriesId, SeriesOptimizationRequest request, SeriesOptimizationService service,
            ICurrentUserContext user, CancellationToken token) =>
            await service.ConfigureAsync(seriesId, request with { ShowNsfw = request.ShowNsfw && user.AllowNsfw }, token)
                ? Results.NoContent() : Results.Conflict())
            .WithName(SeriesOptimizationService.ConfigureOperation)
            .WithSummary("Enable or pause AI Upgrade for a series with a configured background model. Save the user request in tips. Ask before enabling automatic downloads for gaps and recurring replacements. Default to automatic=true and targetHeight=null unless a specific 720, 1080 or 2160 target is requested. Use automatic=false and targetHeight=null to keep existing files. Only include unusually low-bitrate copies at the target when explicitly requested. Originals kept 30 days.")
            .Produces(204).Produces(409);
        optimization.MapPost("/{seriesId:guid}/changes/{changeId:guid}/restore", async (Guid seriesId, Guid changeId,
            IEpisodeRecovery recovery, ICurrentUserContext user, CancellationToken token, bool showNsfw = false) =>
            await recovery.RestoreAsync(seriesId, changeId, !showNsfw || !user.AllowNsfw, token)
                ? Results.NoContent() : Results.Conflict())
            .WithName("RestoreEpisodeUpgrade").WithSummary("Restore the original for one unchanged upgraded episode from 30-day trash.")
            .Produces(204).Produces(409);

        routes.MapGet("/api/assistant/availability", async (IAssistantAvailability access, CancellationToken token) =>
            Results.Ok(await access.ReadAsync(token))).WithTags("Assistant").WithName("GetAssistantAvailability")
            .WithSummary("Check AI availability for navigation without contacting providers.").Produces<AssistantAvailability>();

        var group = routes.MapGroup("/api/assistant").WithTags("Assistant");
        group.AddEndpointFilter(async (context, next) => {
            var http = context.HttpContext;
            var access = http.RequestServices.GetRequiredService<IAssistantAvailability>();
            if (!await access.EnabledAsync(http.RequestAborted)) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, no-store";
            return await next(context);
        });

        group.MapPost("/attachments", async (StartAssistantUpload input, IAssistantAttachments files, CancellationToken token) =>
            await TransferAsync(() => files.StartAsync(input, token)))
            .WithName("StartAssistantUpload").WithSummary("Reserve temporary space for one private attachment.")
            .Produces<AssistantUpload>().Produces<ApiProblem>(400);
        group.MapPut("/attachments/{id:guid}", async (Guid id, long offset, HttpRequest request, IAssistantAttachments files, CancellationToken token) =>
            await TransferAsync(() => files.AppendAsync(id, offset, request.ContentLength ?? 0, request.Body, token)))
            .WithName("AppendAssistantUpload").WithSummary("Append up to eight MiB at a verified byte offset.")
            .Accepts<Stream>("application/octet-stream").Produces<AssistantUpload>().Produces<ApiProblem>(400);
        group.MapDelete("/attachments/{id:guid}", (Guid id, IAssistantAttachments files) =>
            files.Discard(id) ? Results.NoContent() : Results.Conflict())
            .WithName("DiscardAssistantUpload").Produces(204).Produces(409);

        group.MapGet("/scenes/{id:guid}", async (Guid id, IAssistantScene scenes, HttpContext context, CancellationToken token,
            bool showNsfw = false) => {
            context.Response.Headers.CacheControl = "private, no-store";
            return await scenes.PreviewAsync(id, showNsfw, token) is { } consent ? Results.Ok(consent) : Results.NotFound();
        }).RequireAdmin().WithName("PreviewAssistantScene").WithSummary("Check local source and Vision permissions without sharing frames.")
            .Produces<AssistantSceneConsent>().Produces(404);
        group.MapPost("/scenes/{id:guid}", async (Guid id, AssistantSceneRequest request, IAssistantScene scenes,
            HttpContext context, CancellationToken token) => {
            context.Response.Headers.CacheControl = "private, no-store";
            try {
                return await scenes.InspectAsync(id, request, token) is { } frames ? Results.Ok(frames) : Results.Conflict();
            } catch (AssistantRunException ex) {
                return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, ex.Message));
            } catch (Exception) when (!token.IsCancellationRequested) { return Results.Conflict(); }
        }).RequireAdmin().WithName("InspectAssistantScene").WithSummary("Send up to three selected stills to the approved Vision connection.")
            .Produces<MetadataFrame[]>().Produces<ApiProblem>(400).Produces(409);

        group.MapGet("/preferences", async (IAssistantPreferences preferences, HttpContext context, CancellationToken token) => {
            context.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await preferences.ReadAsync(token));
        }).WithName("GetAssistantPreferences").WithSummary("Read your private notes and notification preferences.").Produces<AssistantPreferences>();
        group.MapPut("/preferences", async (AssistantPreferences request, IAssistantPreferences preferences, CancellationToken token) =>
            await preferences.SaveAsync(request, token) ? Results.NoContent() : Results.BadRequest())
            .WithName("SaveAssistantPreferences").WithSummary("Save or clear your assistant notes.").Produces(204).Produces(400);
        group.MapGet("/activity", async (IAssistantPreferences preferences, HttpContext context, CancellationToken token, bool showNsfw = false) => {
            context.Response.Headers.CacheControl = "private, no-store";
            return await preferences.ActivityAsync(showNsfw, token) is { } activity ? Results.Ok(activity) : Results.NoContent();
        }).WithName("GetAssistantActivity").WithSummary("Summarize local assistant activity.").Produces<AssistantActivity>().Produces(204);
        group.MapGet("/usage", async (IAssistantPreferences preferences, HttpContext context, CancellationToken token,
            string? period = null, bool showNsfw = false) => {
            var window = AssistantUsagePeriod.Month;
            if (period != null && !period.TryDecodeAs(out window)) return Results.BadRequest();
            context.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await preferences.UsageAsync(token, window, showNsfw));
        }).RequireAdmin().WithName("GetAssistantUsage").WithSummary("Review model usage and limits by UTC calendar period.").Produces<AssistantUsageReport>().Produces(400);
        group.MapPut("/limits", async (AssistantLimits limits, IAssistantPreferences preferences, CancellationToken token) =>
            await preferences.SetLimitsAsync(limits, token) ? Results.NoContent() : Results.BadRequest())
            .RequireAdmin().WithName("SaveAssistantLimits").WithSummary("Set server-wide assistant limits.").Produces(204).Produces(400);

        group.MapGet("/evidence/{seriesId:guid}/{changeId:guid}", async (Guid seriesId, Guid changeId,
            IEpisodeEvidence evidence, ICurrentUserContext user, HttpContext context, CancellationToken token, bool showNsfw = false) => {
            context.Response.Headers.CacheControl = "private, no-store";
            var pair = await evidence.CompareAsync(seriesId, changeId, !showNsfw || !user.AllowNsfw, token);
            return pair is null ? Results.NotFound() : Results.Ok(pair);
        }).RequireAdmin().WithName("CompareEpisodeUpgrade").WithSummary("Decode matched frames and audio from the verified pair for local review.")
            .Produces<EpisodeEvidence>().Produces(404);

        var finder = group.MapGroup("/content-finder").RequireAdmin();
        finder.MapGet("/", async (IContentFinderSettings settings, CancellationToken token) =>
            Results.Ok(await settings.ReadAsync(token)))
            .WithName("GetContentFinder").WithSummary("Check assisted monitor retries and recent results.").Produces<ContentFinderView>();
        finder.MapPut("/", async (ContentFinderRequest request, IContentFinderSettings settings, CancellationToken token) =>
            await settings.ConfigureAsync(request, token) ? Results.NoContent() : Results.Conflict())
            .WithName("ConfigureContentFinder").WithSummary("Enable or disable assisted searches for missing monitored items.").Produces(204).Produces(409);

        finder.MapPost("/check", async (Guid? entityId, IContentFinderSettings settings, CancellationToken token) =>
            await settings.CheckNowAsync(entityId, token) is int count ? Results.Ok(count) : Results.Conflict())
            .WithName("CheckContentFinder").WithSummary("Prioritize missing monitors and local checks within existing limits.").Produces<int>().Produces(409);
        finder.MapGet("/scope/{id:guid}", async (Guid id, IContentFinderSettings settings, CancellationToken token) =>
            await settings.ScopeAsync(id, token) is { } scope ? Results.Ok(scope) : Results.NotFound())
            .WithName("GetContentScope").WithSummary("Read assisted search preferences for this item and its descendants.").Produces<ContentScopeView>().Produces(404);
        finder.MapPut("/scope/{id:guid}", async (Guid id, ContentScopeRequest request, IContentFinderSettings settings, CancellationToken token) =>
            await settings.SetScopeAsync(id, request, token) ? Results.NoContent() : Results.Conflict())
            .WithName("SetContentScope").WithSummary("Change assisted search on this branch and retry eligible missing items.").Produces(204).Produces(409);
        finder.MapPost("/{bookId:guid}/restore", async (Guid bookId, IContentFinderSettings settings, CancellationToken token) =>
            await settings.RestoreTrackAsync(bookId, token) ? Results.NoContent() : Results.Conflict())
            .WithName("RestoreContentTrack").WithSummary("Restore an archived audiobook entry and protect it from future cleanup.").Produces(204).Produces(409);

        var metadata = group.MapGroup("/metadata-monitor").RequireAdmin();
        metadata.MapPost("/check", async (IMetadataMonitor monitor, CancellationToken token, bool showNsfw = false) =>
            await monitor.CheckNowAsync(showNsfw, token) ? Results.NoContent() : Results.Conflict())
            .WithName("CheckMetadataMonitor").WithSummary("Queue a metadata check after scanning and Identify.").Produces(204).Produces(409);
        metadata.MapGet("/", async (IMetadataMonitor monitor, CancellationToken token, bool showNsfw = false,
            int offset = 0, bool changesOnly = false, bool pendingOnly = false, string? search = null) =>
            Results.Ok(await monitor.ReadAsync(showNsfw, offset, changesOnly, token, pendingOnly, search)))
            .WithName("GetMetadataMonitor").WithSummary("Read library metadata monitoring and recent decisions.").Produces<MetadataMonitorView>();
        metadata.MapPut("/", async (MetadataMonitorRequest request, IMetadataMonitor monitor, CancellationToken token) =>
            await monitor.ConfigureAsync(request, token) ? Results.NoContent() : Results.Conflict())
            .WithName("ConfigureMetadataMonitor").WithSummary("Approve or disable library-wide missing metadata checks.").Produces(204).Produces(409);
        metadata.MapPost("/{reviewId:guid}/select", async (Guid reviewId, MetadataSelection selection, IMetadataMonitor monitor,
            CancellationToken token, bool showNsfw = false) =>
            await monitor.SelectAsync(reviewId, selection, showNsfw, token) is { } result ? Results.Ok(result) : Results.Conflict())
            .WithName("SelectMetadataOption").WithSummary("Preview a stored choice or confirm its unchanged revision.").Produces<MetadataPreview>().Produces(409);
        metadata.MapPost("/{reviewId:guid}/recheck", async (Guid reviewId, IMetadataMonitor monitor,
            CancellationToken token, bool showNsfw = false) =>
            await monitor.RecheckAsync(reviewId, showNsfw, token) ? Results.NoContent() : Results.Conflict())
            .WithName("RecheckMetadataReview").WithSummary("Request another assessment for an unresolved item within the daily budget.").Produces(204).Produces(409);
        metadata.MapPut("/{reviewId:guid}/dismiss", async (Guid reviewId, bool dismissed, IMetadataMonitor monitor,
            CancellationToken token, bool showNsfw = false) =>
            await monitor.DismissAsync(reviewId, dismissed, showNsfw, token) ? Results.NoContent() : Results.Conflict())
            .WithName("DismissMetadataReview").WithSummary("Dismiss or reopen a pending metadata decision.").Produces(204).Produces(409);
        metadata.MapPost("/{reviewId:guid}/undo", async (Guid reviewId, IMetadataMonitor monitor, CancellationToken token, bool showNsfw = false) =>
            await monitor.UndoAsync(reviewId, showNsfw, token) ? Results.NoContent() : Results.Conflict())
            .WithName("UndoMetadataReview").WithSummary("Undo unchanged fields added by a single automatic match.").Produces(204).Produces(409);

        group.MapGet("/status", async (AssistantProviderService providers, CancellationToken token) => Results.Ok(await providers.GetStatusAsync(token)))
            .WithName("GetAssistantStatus")
            .WithSummary("Report whether the assistant has a model and how much dialogue is searchable.")
            .Produces<AssistantStatus>();

        group.MapPost("/moments/search", async (MomentSearchRequest request, MomentSearchService moments, ICurrentUserContext user, CancellationToken token) => {
            var hideNsfw = !request.ShowNsfw || !user.AllowNsfw;
            var limit = Math.Clamp(request.Limit ?? 8, 1, 25);
            var result = request.Terms is { Count: > 0 } terms
                ? await moments.SearchAsync(terms, request.ScopeEntityId, hideNsfw, limit, token)
                : await moments.SearchQuestionAsync(request.Question ?? string.Empty, request.ScopeEntityId, hideNsfw, limit, token);
            return Results.Ok(result);
        })
            .WithName("SearchMoments")
            .WithSummary("Find the episode, film or video where a described moment happens, from dialogue, overviews and titles.")
            .Produces<MomentSearchResult>();

        group.MapPost("/episodes/provider-search", async (ProviderEpisodeSearchRequest request, ProviderEpisodeSearchService search,
            ICurrentUserContext user, CancellationToken token) => {
            var terms = request.Terms is { Count: > 0 } explicitTerms
                ? MomentSearchTerms.Normalize(explicitTerms)
                : MomentSearchTerms.FromQuestion(request.Question ?? string.Empty);
            if (terms.Count == 0) return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, "Provide at least one search term."));
            var seasons = request.SeasonNumbers?.Where(number => number >= 0).Distinct().Take(ProviderEpisodeSearchService.MaxSeasons).ToArray();
            var found = await search.SearchAsync(request.SeriesId, terms, seasons, !request.ShowNsfw || !user.AllowNsfw,
                Math.Clamp(request.Limit ?? 8, 1, 25), token);
            return found.Result is { } result ? Results.Ok(result) : Missing(found.Error ?? "The provider lookup failed.");
        })
            .RequireRequestPermission()
            .WithName("SearchProviderEpisodes")
            .WithSummary("List episodes a series' metadata provider knows that are not in the library and match a described moment.")
            .Produces<ProviderEpisodeSearchResult>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapGet("/activity/history", async (IAssistantActivityReader reader, CancellationToken token, int days = 7,
            string? source = null, bool changesOnly = false, int offset = 0, DateTimeOffset? asOf = null, bool showNsfw = false) => {
            var query = new AssistantActivityQuery(days, source, changesOnly, offset, asOf);
            if (!query.Valid) return Results.BadRequest();
            return Results.Ok(await reader.ReadAsync(query, !showNsfw, token));
        }).WithName("GetAssistantActivityHistory").WithSummary("Browse personal chat decisions and authorized AI background activity.")
            .Produces<AssistantActivityPage>().Produces(400);

        group.MapGet("/tasks", async (IAssistantTaskStore tasks, ICurrentUserContext user, CancellationToken token, bool showNsfw = false) =>
            Results.Ok(await tasks.ListAsync(user.UserId, token, showNsfw && user.AllowNsfw)))
            .WithName("ListAssistantTasks")
            .WithSummary("List my open and recent tasks with their tool steps and pending approvals.")
            .Produces<IReadOnlyList<AssistantTaskView>>();

        group.MapPost("/runs/{id:guid}/pause", async (Guid id, IAssistantTaskStore tasks, ICurrentUserContext user,
            IAssistantRunSignal signal, CancellationToken token) => {
            if (!await tasks.PauseAsync(user.UserId, id, token)) return Missing("No active task found.");
            await signal.NotifyChangedAsync(id, token);
            return Results.NoContent();
        }).WithName("PauseAssistantRun").Produces(StatusCodes.Status204NoContent).Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapPost("/runs/{id:guid}/resume", async (Guid id, IAssistantTaskStore tasks, ICurrentUserContext user,
            IAssistantRunSignal signal, IAssistantConversationStore history, CancellationToken token, bool showNsfw = false) => {
            if (!await history.CanReadRunAsync(user.UserId, id, showNsfw && user.AllowNsfw, token)) return Missing("No paused task found.");
            if (!await tasks.ResumeAsync(user.UserId, id, token)) return Missing("No paused task found.");
            await signal.NotifyQueuedAsync(token);
            return Results.NoContent();
        }).WithName("ResumeAssistantRun").Produces(StatusCodes.Status204NoContent).Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapGet("/conversations", async (AssistantConversationService chats, CancellationToken token, bool showNsfw = false) =>
            Results.Ok(await chats.ListAsync(token, showNsfw)))
            .WithName("ListAssistantConversations")
            .WithSummary("List my assistant conversations, most recent first.")
            .Produces<IReadOnlyList<AssistantConversationSummary>>();

        group.MapGet("/conversations/{id:guid}", async (Guid id, AssistantConversationService chats, CancellationToken token, bool showNsfw = false) => {
            if (await chats.GetAsync(id, token, showNsfw) is not { } conversation) return Missing("Conversation not found.");
            var messages = conversation.Messages.Select(item => new AssistantUiMessage(
                item.Message.Id.ToString(),
                item.Message.Role,
                item.Message.RunId is { } runId
                    ? AiSdkUiMessageProjector.Parts(runId, item.Events)
                    : [JsonSerializer.SerializeToElement(new JsonObject { ["type"] = AiSdkUiStreamProtocol.TextPart, ["text"] = item.Message.Text })],
                item.Message.RunId,
                item.Message.RunStatus?.ToCode())).ToArray();
            var model = conversation.Selection is { } selection
                ? new AssistantModelChoice(selection.ProviderId, selection.Model, selection.ReasoningEffort?.ToCode())
                : null;
            return Results.Ok(new AssistantConversationDetail(id, conversation.Title, messages, model));
        })
            .WithName("GetAssistantConversation")
            .WithSummary("Read one of my conversations as AI SDK UI messages.")
            .Produces<AssistantConversationDetail>()
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapDelete("/conversations/{id:guid}", async (Guid id, AssistantConversationService chats, CancellationToken token) =>
            await chats.DeleteAsync(id, token) ? Results.NoContent() : Missing("Conversation not found."))
            .WithName("DeleteAssistantConversation")
            .WithSummary("Delete one of my conversations and its runs.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapPatch("/conversations/{id:guid}", async (Guid id, RenameAssistantConversationRequest request, AssistantConversationService chats, CancellationToken token) => {
            var (found, error) = await chats.RenameAsync(id, request, token);
            if (error is not null) return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, error));
            return found ? Results.NoContent() : Missing("Conversation not found.");
        })
            .WithName("RenameAssistantConversation")
            .WithSummary("Rename one of my conversations.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapPost("/conversations/{id:guid}/retry", async (HttpContext context, Guid id, RetryAssistantMessageRequest request,
            AssistantConversationService chats, IAssistantRunSignal signal) => {
            var sent = await chats.RetryAsync(id, request, context.RequestAborted);
            if (sent.NotFound) return Missing("Conversation not found.");
            if (sent.Error is { } error || sent.Started is not { } started) {
                return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, sent.Error ?? "The message could not be answered again."));
            }
            await StreamAsync(context, chats, signal, started.RunId, started.AssistantMessageId, started.ConversationId, 0);
            return Results.Empty;
        })
            .WithName("RetryAssistantMessage")
            .WithSummary("Answer my conversation's last message again, optionally edited or with another model, streamed like a new message.")
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream")
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapGet("/chat-models", async (bool? includeCatalog, AssistantChatModelService service, CancellationToken token) => Results.Ok(await service.ListAsync(token, includeCatalog == true)))
            .WithName("ListAssistantChatModels")
            .WithSummary("List the models I can choose in chat, default first.")
            .Produces<AssistantChatModelsView>();
        group.MapPut("/chat-models", async (SaveAssistantChatModelsRequest request, AssistantChatModelService service, CancellationToken token) => {
            var (view, error) = await service.SaveAsync(request, token);
            return error is not null ? Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, error)) : Results.Ok(view);
        })
            .RequireAdmin()
            .WithName("SaveAssistantChatModels")
            .WithSummary("Choose which models people may pick in chat besides the default. Each must call tools.")
            .Produces<AssistantChatModelsView>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapPost("/chat", async (HttpContext context, SendAssistantMessageRequest request, AssistantConversationService chats, IAssistantRunSignal signal) => {
            var sent = await chats.SendAsync(request, context.RequestAborted);
            if (sent.NotFound) return Missing("Conversation not found.");
            if (sent.Error is { } error || sent.Started is not { } started) {
                return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, sent.Error ?? "The message could not be sent."));
            }
            await StreamAsync(context, chats, signal, started.RunId, started.AssistantMessageId, started.ConversationId, 0);
            return Results.Empty;
        })
            .WithName("SendAssistantMessage")
            .WithSummary("Send a message and stream the answer as an AI SDK UI message stream (server-sent events).")
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream")
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapGet("/runs/{id:guid}/stream", async (HttpContext context, Guid id, AssistantConversationService chats, IAssistantRunSignal signal,
            IAssistantConversationStore history, ICurrentUserContext user, bool showNsfw = false) => {
            if (!await history.CanReadRunAsync(user.UserId, id, showNsfw && user.AllowNsfw, context.RequestAborted)) return Missing("Run not found.");
            if (await chats.GetOwnedRunAsync(id, context.RequestAborted) is not { } run) return Missing("Run not found.");
            await StreamAsync(context, chats, signal, run.RunId, run.AssistantMessageId, run.ConversationId, 0);
            return Results.Empty;
        })
            .WithName("StreamAssistantRun")
            .WithSummary("Replay and follow one of my runs as an AI SDK UI message stream, for example after navigating or reloading.")
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream")
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapPost("/runs/{id:guid}/cancel", async (Guid id, AssistantConversationService chats, CancellationToken token) =>
            await chats.CancelAsync(id, token) ? Results.NoContent() : Missing("Run not found."))
            .WithName("CancelAssistantRun")
            .WithSummary("Stop one of my runs.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapPost("/proposals/{id:guid}/decision", async (Guid id, DecideAssistantProposalRequest request,
            AssistantProposalService proposals, IAssistantConversationStore history, ICurrentUserContext user, CancellationToken token, bool showNsfw = false) => {
            if (!await history.CanReadProposalAsync(user.UserId, id, showNsfw && user.AllowNsfw, token)) return Missing("Proposal not found.");
            var (outcome, proposal) = await proposals.DecideAsync(id, request.Approve, token);
            return outcome switch {
                AssistantDecisionOutcome.Decided => Results.Ok(proposal),
                AssistantDecisionOutcome.AdminRequired => Results.Json(new ApiProblem(ApiProblemCodes.AdminRequired, "Administrator access is required."),
                    statusCode: StatusCodes.Status403Forbidden),
                AssistantDecisionOutcome.AlreadyDecided => Results.Conflict(new ApiProblem(ApiProblemCodes.AssistantProposalDecided, "This proposal was already decided.")),
                AssistantDecisionOutcome.Forbidden => Results.Json(new ApiProblem(ApiProblemCodes.RequestPermissionRequired, "You are not allowed to request content."),
                    statusCode: StatusCodes.Status403Forbidden),
                _ => Missing("Proposal not found.")
            };
        })
            .WithName("DecideAssistantProposal")
            .WithSummary("Approve or decline a change the assistant proposed in one of my conversations. Approving applies it as me.")
            .Produces<AssistantProposalView>()
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict);

        group.MapPost("/proposals/{id:guid}/undo", async (Guid id, AssistantProposalService proposals, IAssistantConversationStore history, ICurrentUserContext user, CancellationToken token, bool showNsfw = false) => {
            if (!await history.CanReadProposalAsync(user.UserId, id, showNsfw && user.AllowNsfw, token)) return Missing("Proposal not found.");
            var (outcome, proposal) = await proposals.UndoAsync(id, token);
            return outcome switch {
                AssistantDecisionOutcome.Decided => Results.Ok(proposal),
                AssistantDecisionOutcome.AdminRequired => Results.Json(new ApiProblem(ApiProblemCodes.AdminRequired, "Administrator access is required."),
                    statusCode: StatusCodes.Status403Forbidden),
                AssistantDecisionOutcome.AlreadyDecided => Results.Conflict(new ApiProblem(ApiProblemCodes.AssistantProposalDecided, "This change cannot be undone now.")),
                _ => Missing("Proposal not found.")
            };
        })
            .WithName("UndoAssistantProposal")
            .WithSummary("Reverse a change I approved from the assistant, restoring what it replaced.")
            .Produces<AssistantProposalView>()
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict);

        group.MapGet("/app-actions", (AssistantAppActionCatalogBuilder catalog) => Results.Ok(catalog.Catalog))
            .WithName("ListAssistantAppActions")
            .WithSummary("Every app command the assistant can look up, read through or propose, with its parameters and body schema.")
            .Produces<AssistantAppActionCatalog>();

        group.MapChatGpt();
        var providers = group.MapGroup("/providers").RequireAdmin();
        providers.MapGet("/", async (AssistantProviderService service, CancellationToken token) => Results.Ok(await service.ListAsync(token)))
            .WithName("ListAssistantProviders")
            .WithSummary("List configured model providers.")
            .Produces<IReadOnlyList<AssistantProviderView>>();
        providers.MapPost("/", async (SaveAssistantProviderRequest request, AssistantProviderService service, CancellationToken token) =>
            ProviderResult(await service.SaveAsync(null, request, token)))
            .WithName("CreateAssistantProvider")
            .WithSummary("Add a model provider.")
            .Produces<AssistantProviderView>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);
        providers.MapPut("/{id:guid}", async (Guid id, SaveAssistantProviderRequest request, AssistantProviderService service, CancellationToken token) =>
            ProviderResult(await service.SaveAsync(id, request, token)))
            .WithName("UpdateAssistantProvider")
            .WithSummary("Replace a model provider's settings. Omit the API key to keep the saved one.")
            .Produces<AssistantProviderView>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);
        providers.MapDelete("/{id:guid}", async (Guid id, AssistantProviderService service, CancellationToken token) =>
            await service.DeleteAsync(id, token) ? Results.NoContent() : Missing("Provider not found."))
            .WithName("DeleteAssistantProvider")
            .WithSummary("Remove a model provider and its saved key.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);
        providers.MapPost("/{id:guid}/test", async (Guid id, AssistantProviderService service, CancellationToken token) =>
            await service.TestAsync(id, token) is { } result ? Results.Ok(result) : Missing("Provider not found or disabled."))
            .WithName("TestAssistantProvider")
            .WithSummary("Check a provider answers by reading its model list. No library data is sent.")
            .Produces<AssistantProviderTestResult>()
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);
        providers.MapGet("/{id:guid}/models", async (Guid id, bool? refresh, IAssistantModelCatalog catalog, CancellationToken token) =>
            await catalog.GetAsync(id, refresh ?? false, token) is { } models ? Results.Ok(models) : Missing("Provider not found."))
            .WithName("ListAssistantProviderModels")
            .WithSummary("List the models a provider offers, with what each can do and costs.")
            .Produces<AssistantModelCatalogView>()
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);
        providers.MapGet("/{id:guid}/account", async (Guid id, IAssistantModelCatalog catalog, CancellationToken token) =>
            await catalog.GetAccountAsync(id, token) is { } account ? Results.Ok(account) : Results.NoContent())
            .WithName("GetAssistantProviderAccount")
            .WithSummary("Read spending on the provider account, when the provider reports it.")
            .Produces<AssistantProviderAccountView>()
            .Produces(StatusCodes.Status204NoContent);
        providers.MapPost("/openrouter/connect", (StartOpenRouterConnectionRequest request, AssistantProviderService service) => {
                var started = service.StartOpenRouterConnection(request);
                return started.Start is { } start ? Results.Ok(start) : Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, started.Error!));
            })
            .WithName("StartOpenRouterConnection")
            .WithSummary("Start signing in to OpenRouter. Returns the page where the person approves a key.")
            .Produces<OpenRouterConnectionStart>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);
        providers.MapPost("/openrouter/complete", async (CompleteOpenRouterConnectionRequest request, AssistantProviderService service, CancellationToken token) =>
            ProviderResult(await service.CompleteOpenRouterConnectionAsync(request, token)))
            .WithName("CompleteOpenRouterConnection")
            .WithSummary("Finish signing in to OpenRouter and save the issued key.")
            .Produces<AssistantProviderView>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        var models = group.MapGroup("/models").RequireAdmin();
        models.MapGet("/", async (AssistantModelSettingsService service, CancellationToken token) => Results.Ok(await service.ListAsync(token)))
            .WithName("ListAssistantModelAssignments")
            .WithSummary("List the model chosen for each kind of work.")
            .Produces<IReadOnlyList<AssistantModelAssignmentView>>();
        models.MapPut("/{role}", async (string role, SaveAssistantModelAssignmentRequest request, AssistantModelSettingsService service, CancellationToken token) => {
                var edit = await service.SaveAsync(role, request, token);
                return edit.Error is { } error ? Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, error)) : Results.Ok(edit.Assignment);
            })
            .WithName("SaveAssistantModelAssignment")
            .WithSummary("Choose or clear the model for one kind of work. The model must be able to do that work.")
            .Produces<AssistantModelAssignmentView>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);
    }

    /// <summary>
    /// Streams a run from its event log until it finishes or the client disconnects. Disconnecting
    /// does not stop the run; it keeps executing in the worker and can be resumed.
    /// </summary>
    private static async Task StreamAsync(
        HttpContext context,
        AssistantConversationService chats,
        IAssistantRunSignal signal,
        Guid runId,
        Guid messageId,
        Guid? conversationId,
        long after) {
        var response = context.Response;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache, no-transform";
        response.Headers["X-Accel-Buffering"] = "no";
        response.Headers[AiSdkUiStreamProtocol.HeaderName] = AiSdkUiStreamProtocol.HeaderValue;
        var token = context.RequestAborted;
        var projector = new AiSdkUiMessageProjector(runId);
        var lastWrite = DateTimeOffset.UtcNow;
        try {
            await WriteAsync(response, projector.StartChunk(messageId, conversationId), token);
            while (!token.IsCancellationRequested) {
                var events = await chats.ReadEventsAsync(runId, after, token);
                foreach (var item in events) {
                    after = item.Sequence;
                    foreach (var chunk in projector.Chunks(item)) await WriteAsync(response, chunk, token);
                }
                if (events.Count == 1000) continue;
                if (projector.Finished) break;
                if (events.Count == 0) {
                    var current = await chats.GetOwnedRunAsync(runId, token);
                    if (current is null) break;
                    if (current.Status == AssistantRunStatus.Failed) {
                        var failed = new AssistantStatusEvent(current.Status.ToCode(), "The worker stopped before finishing this task.");
                        var fallback = new AssistantRunEvent(runId, after + 1, AssistantEventKind.Status,
                            JsonSerializer.SerializeToElement(failed, AssistantJson.Options), DateTimeOffset.UtcNow);
                        foreach (var chunk in projector.Chunks(fallback)) await WriteAsync(response, chunk, token);
                        break;
                    }
                }
                if (events.Count > 0) {
                    lastWrite = DateTimeOffset.UtcNow;
                } else {
                    await signal.WaitForChangeAsync(runId, StreamWait, token);
                    if (DateTimeOffset.UtcNow - lastWrite >= StreamWait) {
                        // Comment lines keep idle proxies from closing a quiet stream.
                        await response.WriteAsync(": keep-alive\n\n", token);
                        lastWrite = DateTimeOffset.UtcNow;
                    }
                }
                await response.Body.FlushAsync(token);
            }
            foreach (var chunk in projector.Close()) await WriteAsync(response, chunk, token);
            await response.WriteAsync($"data: {AiSdkUiStreamProtocol.Done}\n\n", token);
            await response.Body.FlushAsync(token);
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            // The client left; the run continues in the worker.
        }
    }

    private static async Task WriteAsync(HttpResponse response, JsonObject chunk, CancellationToken token) {
        await response.WriteAsync("data: " + chunk.ToJsonString() + "\n\n", token);
        await response.Body.FlushAsync(token);
    }

    private static IResult ProviderResult(AssistantProviderEdit edit) {
        if (edit.Error is { } error) return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, error));
        return edit.Provider is { } provider ? Results.Ok(provider) : Missing("Provider not found.");
    }

    private static IResult Missing(string message) => Results.NotFound(new ApiProblem(ApiProblemCodes.NotFound, message));
}
