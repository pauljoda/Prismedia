using Microsoft.Extensions.DependencyInjection;
using Prismedia.Application.Assistant.Moments;
using Prismedia.Application.Assistant.ProviderEpisodes;
using Prismedia.Application.Assistant.Tools;

namespace Prismedia.Application.Assistant;

/// <summary>Registers the assistant's application services and tools.</summary>
public static class AssistantRegistration {
    /// <summary>Adds services shared by the API and the worker.</summary>
    public static void AddAssistantApplication(IServiceCollection services) {
        services.AddScoped<MomentSearchService>();
        services.AddScoped<SubtitleCueIndexer>();
        services.AddScoped<AssistantConversationService>();
        services.AddScoped<AssistantProviderService>();
        services.AddScoped<AssistantModelSettingsService>();
        services.AddScoped<AssistantChatModelService>();
        services.AddScoped<AssistantAgentLoop>();
        services.AddScoped<AssistantRunExecutor>();
        services.AddScoped<AssistantToolRegistry>();
        services.AddScoped<ProviderEpisodeSearchService>();
        services.AddScoped<IProviderEpisodeReader, PluginProviderEpisodeReader>();

        services.AddScoped<IAssistantTool, SearchMomentsTool>();
        services.AddScoped<IAssistantTool, FindTitlesTool>();
        services.AddScoped<IAssistantTool, RecallTitlesTool>();
        services.AddScoped<IAssistantTool, ReadActivityTool>();
        services.AddScoped<AssistantSeriesReview>();
        services.AddScoped<SeriesOptimizationService>();
        services.AddScoped<SeriesAssessmentService>();
        services.AddScoped<OptimizeEpisodesSkill>();
        services.AddScoped<IAssistantTool, InvestigateSeriesTool>();
        services.AddScoped<IAssistantTool, RequestMissingEpisodesTool>();
        services.AddScoped<IAssistantTool, GetEntityTool>();
        services.AddScoped<IAssistantTool, ListChildrenTool>();
        services.AddScoped<IAssistantTool, ReadTranscriptTool>();
        services.AddScoped<IAssistantTool, ImportAttachmentTool>();
        services.AddScoped<IAssistantTool, SearchProviderEpisodesTool>();
        services.AddScoped<AssistantTitleRequest>(provider => {
            var requests = provider.GetRequiredService<Requests.RequestCommitService>();
            return (id, hideNsfw, token) => requests.RequestEntityAsync(id, hideNsfw, token);
        });
        services.AddScoped<AssistantProviderTitles>();
        services.AddScoped<IAssistantTool, FindProviderTitlesTool>();
        services.AddScoped<IAssistantTool, RequestProviderTitleTool>();
        services.AddScoped<AssistantProviderTitleRequest>(provider => {
            var reviews = provider.GetRequiredService<Requests.IPluginRequestReviewSource>();
            var requests = provider.GetRequiredService<Requests.RequestCommitService>();
            return async (request, hideNsfw, token) =>
                AssistantProviderTitles.Parse(request.Title.Request) is { } target && await reviews.ReviewAsync(target, hideNsfw, token) is { } review
                    ? await requests.CommitReviewedAsync(AssistantProviderTitles.CommitFor(request, review), hideNsfw, token)
                    : null;
        });
        services.AddScoped<AssistantProposalService>();
        services.AddScoped<IAssistantTool, ListCollectionsTool>();
        services.AddScoped<IAssistantTool, MarkWatchedTool>();
        services.AddScoped<IAssistantTool, SetFavoriteTool>();
        services.AddScoped<IAssistantTool, RateTitlesTool>();
        services.AddScoped<IAssistantTool, AddToCollectionTool>();
        services.AddScoped<IAssistantTool, RequestTitlesTool>();
        services.AddScoped<IAssistantTool, ContinueWatchingTool>();
        services.AddScoped<IAssistantTool, RecentlyWatchedTool>();
        services.AddScoped<IAssistantTool, RecentlyAddedTool>();
        services.AddScoped<IAssistantTool, FindSettingsTool>();
        services.AddScoped<IAssistantTool, ProposeSettingTool>();
        services.AddScoped<IAssistantTool, FindAppActionsTool>();
        services.AddScoped<IAssistantTool, DescribeAppActionTool>();
        services.AddScoped<IAssistantTool, ReadAppTool>();
        services.AddScoped<IAssistantTool, ProposeAppActionTool>();
    }
}
