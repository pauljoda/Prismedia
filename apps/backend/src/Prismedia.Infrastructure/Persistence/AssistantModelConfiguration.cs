using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Persistence;

internal static partial class PrismediaModelConfiguration {
    private static void ConfigureAssistantTables(ModelBuilder modelBuilder) {
        modelBuilder.Entity<AssistantPreferenceRow>(entity => {
            entity.ToTable("assistant_preferences");
            entity.HasKey(row => row.UserId);
            entity.Property(row => row.UserId).HasColumnName("user_id").ValueGeneratedNever();
            entity.Property(row => row.Chat).HasColumnName("chat");
            entity.Property(row => row.Upgrade).HasColumnName("upgrade");
            entity.Property(row => row.ShowActivity).HasColumnName("show_activity");
            entity.HasOne<UserRow>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<AssistantLimitRow>(entity => {
            entity.ToTable("assistant_limits");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.DailyCalls).HasColumnName("daily_calls");
            entity.Property(row => row.MonthlyCalls).HasColumnName("monthly_calls");
            entity.Property(row => row.DailyAutomationCalls).HasColumnName("daily_automation_calls");
            entity.Property(row => row.DailyAutomationTokens).HasColumnName("daily_automation_tokens");
            entity.Property(row => row.WeeklyPlanAutomationCalls).HasColumnName("weekly_plan_automation_calls");
            entity.Property(row => row.DailyUsd).HasColumnName("daily_usd");
            entity.Property(row => row.MonthlyUsd).HasColumnName("monthly_usd");
        });
        modelBuilder.Entity<AssistantCallRow>(entity => {
            entity.ToTable("assistant_calls");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.At).HasColumnName("at");
            entity.Property(row => row.Connection).HasColumnName("connection");
            entity.Property(row => row.Model).HasColumnName("model");
            entity.Property(row => row.Role).HasColumnName("role");
            entity.Property(row => row.Work).HasColumnName("work");
            entity.Property(row => row.ConversationId).HasColumnName("conversation_id");
            entity.HasOne<AssistantConversationRow>().WithMany().HasForeignKey(row => row.ConversationId).OnDelete(DeleteBehavior.SetNull);
            entity.Property(row => row.Automation).HasColumnName("automation");
            entity.Property(row => row.Plan).HasColumnName("plan");
            entity.Property(row => row.InputTokens).HasColumnName("input_tokens");
            entity.Property(row => row.OutputTokens).HasColumnName("output_tokens");
            entity.Property(row => row.EstimatedUsd).HasColumnName("estimated_usd");
            entity.HasIndex(row => row.At);
        });
        modelBuilder.Entity<ContentFinderRow>(entity => {
            entity.ToTable("assistant_content_finder");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.Enabled).HasColumnName("enabled");
            entity.Property(row => row.Revision).HasColumnName("revision").IsConcurrencyToken();
            entity.Property(row => row.Day).HasColumnName("day");
            entity.Property(row => row.Calls).HasColumnName("calls");
            entity.HasOne<UserRow>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ContentScopeRow>(entity => {
            entity.ToTable("assistant_content_scopes");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id").ValueGeneratedNever();
            entity.Property(row => row.Enabled).HasColumnName("enabled").IsConcurrencyToken();
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ContentInspectionRow>(entity => {
            entity.ToTable("assistant_content_inspections");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id").ValueGeneratedNever();
            entity.Property(row => row.CheckedAt).HasColumnName("checked_at").IsConcurrencyToken();
            entity.Property(row => row.Finding).HasColumnName("finding");
            entity.Property(row => row.TrackId).HasColumnName("track_id");
            entity.Property(row => row.ArchivedAt).HasColumnName("archived_at");
            entity.Property(row => row.RestoredAt).HasColumnName("restored_at").IsConcurrencyToken();
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.TrackId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<ContentRetryRow>(entity => {
            entity.ToTable("assistant_content_retries");
            entity.HasKey(row => row.AttemptId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.AcquisitionId).HasColumnName("acquisition_id");
            entity.Property(row => row.AttemptId).HasColumnName("attempt_id").ValueGeneratedNever();
            entity.Property(row => row.NewReleases).HasColumnName("new_releases");
            entity.Property(row => row.Found).HasColumnName("found");
            entity.Property(row => row.RetryAfter).HasColumnName("retry_after");
            entity.HasIndex(row => new { row.EntityId, row.At });
            entity.Property(row => row.At).HasColumnName("at");
            entity.Property(row => row.Result).HasColumnName("result");
            entity.Property(row => row.Query).HasColumnName("query");
            entity.HasIndex(row => row.At);
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<MetadataMonitorRow>(entity => {
            entity.ToTable("assistant_metadata_monitor");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.Enabled).HasColumnName("enabled");
            entity.Property(row => row.IncludeNsfw).HasColumnName("include_nsfw");
            entity.Property(row => row.Coverage).HasColumnName("coverage");
            entity.Property(row => row.Revision).HasColumnName("revision").IsConcurrencyToken();
            entity.Property(row => row.Lease).HasColumnName("lease").IsConcurrencyToken();
            entity.Property(row => row.Due).HasColumnName("due");
            entity.Property(row => row.Status).HasColumnName("status");
            entity.Property(row => row.Day).HasColumnName("day");
            entity.Property(row => row.Calls).HasColumnName("calls");
        });
        modelBuilder.Entity<MetadataReviewRow>(entity => {
            entity.ToTable("assistant_metadata_reviews");
            entity.Property(row => row.Coverage).HasColumnName("coverage");
            entity.Property(row => row.FrameCheckJson).HasColumnName("frame_check").HasColumnType("jsonb");
            entity.Property(row => row.OptionsJson).HasColumnName("options").HasColumnType("jsonb");
            entity.Property(row => row.DismissedAt).HasColumnName("dismissed_at").IsConcurrencyToken();
            entity.Property(row => row.CollectionOwnerId).HasColumnName("collection_owner_id");
            entity.Property(row => row.AdditionsJson).HasColumnName("additions").HasColumnType("jsonb");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.At).HasColumnName("at");
            entity.Property(row => row.Version).HasColumnName("version");
            entity.Property(row => row.Provider).HasColumnName("provider");
            entity.Property(row => row.Model).HasColumnName("model");
            entity.Property(row => row.Match).HasColumnName("match");
            entity.Property(row => row.Reason).HasColumnName("reason");
            entity.Property(row => row.Description).HasColumnName("description");
            entity.Property(row => row.Classification).HasColumnName("classification");
            entity.Property(row => row.SentExcerpts).HasColumnName("sent_excerpts");
            entity.Property(row => row.UndoneAt).HasColumnName("undone_at").IsConcurrencyToken();
            entity.Property(row => row.RetryAt).HasColumnName("retry_at");
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(row => new { row.EntityId, row.Version });
            entity.HasIndex(row => row.At);
        });
        modelBuilder.Entity<EpisodeUpgradeRow>(entity => {
            entity.ToTable("assistant_episode_upgrades");
            entity.HasKey(row => row.ChildId);
            entity.Property(row => row.ChildId).HasColumnName("child_id").ValueGeneratedNever();
            entity.Property(row => row.ParentId).HasColumnName("parent_id");
            entity.Property(row => row.SeriesId).HasColumnName("series_id");
            entity.Property(row => row.Revision).HasColumnName("revision");
            entity.Property(row => row.EpisodeId).HasColumnName("episode_id");
            entity.Property(row => row.Title).HasColumnName("title");
            entity.Property(row => row.Release).HasColumnName("release");
            entity.Property(row => row.RequireDialogueImprovement).HasColumnName("require_dialogue_improvement");
            entity.Property(row => row.CreatedAt).HasColumnName("created_at");
            entity.Property(row => row.InstalledAt).HasColumnName("installed_at");
            entity.Property(row => row.RestoredAt).HasColumnName("restored_at").IsConcurrencyToken();
            entity.Property(row => row.ExpiredAt).HasColumnName("expired_at");
            entity.Property(row => row.ReceiptJson).HasColumnName("receipt").HasColumnType("jsonb");
            entity.HasIndex(row => new { row.SeriesId, row.CreatedAt });
            entity.HasIndex(row => row.InstalledAt);
        });
        modelBuilder.Entity<SeriesOptimizationRow>(entity => {
            entity.ToTable("assistant_series_optimizations");
            entity.HasKey(row => row.SeriesId);
            entity.Property(row => row.SeriesId).HasColumnName("series_id").ValueGeneratedNever();
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.Enabled).HasColumnName("enabled");
            entity.Property(row => row.PreferencesJson).HasColumnName("preferences").HasColumnType("jsonb");
            entity.Property(row => row.Revision).HasColumnName("revision").IsConcurrencyToken();
            entity.Property(row => row.Resting).HasColumnName("resting");
            entity.Property(row => row.KnownEpisodes).HasColumnName("known_episodes");
            entity.Property(row => row.HideNsfw).HasColumnName("hide_nsfw");
            entity.Property(row => row.NextCheck).HasColumnName("next_check");
            entity.Property(row => row.LeaseId).HasColumnName("lease_id").IsConcurrencyToken();
            entity.Property(row => row.LeaseUntil).HasColumnName("lease_until");
            entity.Property(row => row.Cursor).HasColumnName("cursor");
            entity.HasIndex(row => new { row.Enabled, row.NextCheck });
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.SeriesId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UserRow>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SeriesOptimizationEventRow>(entity => {
            entity.ToTable("assistant_series_optimization_events");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.SeriesId).HasColumnName("series_id");
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.At).HasColumnName("at");
            entity.Property(row => row.Description).HasColumnName("description");
            entity.Property(row => row.ReportJson).HasColumnName("report_json").HasColumnType("jsonb");
            entity.HasIndex(row => new { row.SeriesId, row.At });
            entity.HasOne<SeriesOptimizationRow>().WithMany().HasForeignKey(row => row.SeriesId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AssistantProviderRow>(entity => {
            entity.ToTable("assistant_providers");
            entity.Property(row => row.OwnerUserId).HasColumnName("owner_user_id");
            entity.Property(row => row.AllowAutomation).HasColumnName("allow_automation");
            entity.HasIndex(row => new { row.OwnerUserId, row.Kind });
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.Name).HasColumnName("name").HasMaxLength(60).IsRequired();
            entity.Property(row => row.Kind).HasColumnName("kind").HasMaxLength(32)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<AssistantProviderKind>()).IsRequired();
            entity.Property(row => row.Endpoint).HasColumnName("endpoint").HasMaxLength(500);
            entity.Property(row => row.Enabled).HasColumnName("enabled");
            entity.Property(row => row.EgressJson).HasColumnName("egress_json").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.ApiKeyEncrypted).HasColumnName("api_key_encrypted");
            entity.Property(row => row.CreatedAt).HasColumnName("created_at");
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        });

        modelBuilder.Entity<AssistantModelAssignmentRow>(entity => {
            entity.ToTable("assistant_model_assignments");
            entity.HasKey(row => row.Role);
            entity.Property(row => row.Role).HasColumnName("role").HasMaxLength(32)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<AssistantModelRole>());
            entity.Property(row => row.ProviderId).HasColumnName("provider_id");
            entity.Property(row => row.Model).HasColumnName("model").HasMaxLength(200).IsRequired();
            entity.Property(row => row.ReasoningEffort).HasColumnName("reasoning_effort").HasMaxLength(16)
                .HasConversion(value => value.HasValue ? value.Value.ToCode() : null,
                    value => value == null ? null : value.DecodeAs<AssistantReasoningEffort>());
            entity.Property(row => row.MaxOutputTokens).HasColumnName("max_output_tokens");
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasIndex(row => row.ProviderId);
            entity.HasOne<AssistantProviderRow>().WithMany().HasForeignKey(row => row.ProviderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AssistantChatModelOptionRow>(entity => {
            entity.ToTable("assistant_chat_model_options");
            entity.HasKey(row => new { row.ProviderId, row.Model });
            entity.Property(row => row.ProviderId).HasColumnName("provider_id");
            entity.Property(row => row.Model).HasColumnName("model").HasMaxLength(200);
            entity.Property(row => row.Sort).HasColumnName("sort");
            entity.Property(row => row.CreatedAt).HasColumnName("created_at");
            entity.HasOne<AssistantProviderRow>().WithMany().HasForeignKey(row => row.ProviderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AssistantConversationRow>(entity => {
            entity.ToTable("assistant_conversations");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.Title).HasColumnName("title").HasMaxLength(120).IsRequired();
            entity.Property(row => row.ModelProviderId).HasColumnName("model_provider_id");
            entity.Property(row => row.Model).HasColumnName("model").HasMaxLength(200);
            entity.Property(row => row.ReasoningEffort).HasColumnName("reasoning_effort").HasMaxLength(16)
                .HasConversion(value => value.HasValue ? value.Value.ToCode() : null,
                    value => value == null ? null : value.DecodeAs<AssistantReasoningEffort>());
            entity.HasOne<AssistantProviderRow>().WithMany().HasForeignKey(row => row.ModelProviderId).OnDelete(DeleteBehavior.SetNull);
            entity.Property(row => row.CreatedAt).HasColumnName("created_at");
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasIndex(row => new { row.UserId, row.UpdatedAt });
            entity.HasOne<UserRow>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AssistantMessageRow>(entity => {
            entity.ToTable("assistant_messages");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.ConversationId).HasColumnName("conversation_id");
            entity.Property(row => row.Role).HasColumnName("role").HasMaxLength(16)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<AssistantMessageRole>()).IsRequired();
            entity.Property(row => row.Text).HasColumnName("text").IsRequired();
            entity.Property(row => row.RunId).HasColumnName("run_id");
            entity.Property(row => row.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(row => new { row.ConversationId, row.CreatedAt });
            entity.HasOne<AssistantConversationRow>().WithMany().HasForeignKey(row => row.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AssistantRunRow>(entity => {
            entity.ToTable("assistant_runs");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.ConversationId).HasColumnName("conversation_id");
            entity.Property(row => row.AssistantMessageId).HasColumnName("assistant_message_id");
            entity.Property(row => row.Origin).HasColumnName("origin").HasMaxLength(32)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<AssistantRunOrigin>()).IsRequired();
            entity.Property(row => row.Status).HasColumnName("status").HasMaxLength(32)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<AssistantRunStatus>()).IsRequired();
            entity.Property(row => row.Prompt).HasColumnName("prompt").IsRequired();
            entity.Property(row => row.ContextEntityId).HasColumnName("context_entity_id");
            entity.Property(row => row.AttachmentsJson).HasColumnName("attachments_json").HasColumnType("jsonb");
            entity.Property(row => row.AdditionalContextEntityIds).HasColumnName("additional_context_entity_ids");
            entity.Property(row => row.ContextRoute).HasColumnName("context_route").HasMaxLength(300);
            entity.Property(row => row.ContextPositionSeconds).HasColumnName("context_position_seconds");
            entity.Property(row => row.HideNsfw).HasColumnName("hide_nsfw");
            entity.Property(row => row.ProviderId).HasColumnName("provider_id");
            entity.Property(row => row.Model).HasColumnName("model").HasMaxLength(200);
            entity.Property(row => row.ReasoningEffort).HasColumnName("reasoning_effort").HasMaxLength(16)
                .HasConversion(value => value.HasValue ? value.Value.ToCode() : null,
                    value => value == null ? null : value.DecodeAs<AssistantReasoningEffort>());
            entity.Property(row => row.Autonomy).HasColumnName("autonomy").HasMaxLength(32)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<AssistantAutonomyLevel>()).IsRequired();
            entity.Property(row => row.BudgetJson).HasColumnName("budget_json").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.CancelRequested).HasColumnName("cancel_requested");
            entity.Property(row => row.ClaimedBy).HasColumnName("claimed_by").HasMaxLength(200);
            entity.Property(row => row.HeartbeatAt).HasColumnName("heartbeat_at");
            entity.Property(row => row.Error).HasColumnName("error");
            entity.Property(row => row.ModelCalls).HasColumnName("model_calls");
            entity.Property(row => row.ToolCalls).HasColumnName("tool_calls");
            entity.Property(row => row.InputTokens).HasColumnName("input_tokens");
            entity.Property(row => row.OutputTokens).HasColumnName("output_tokens");
            entity.Property(row => row.CreatedAt).HasColumnName("created_at");
            entity.Property(row => row.StartedAt).HasColumnName("started_at");
            entity.Property(row => row.CompletedAt).HasColumnName("completed_at");
            entity.HasIndex(row => new { row.Status, row.CreatedAt });
            entity.HasIndex(row => row.ConversationId);
            entity.HasOne<UserRow>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AssistantConversationRow>().WithMany().HasForeignKey(row => row.ConversationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AssistantProviderRow>().WithMany().HasForeignKey(row => row.ProviderId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<AssistantRunEventRow>(entity => {
            entity.ToTable("assistant_run_events");
            entity.HasKey(row => new { row.RunId, row.Sequence });
            entity.Property(row => row.RunId).HasColumnName("run_id");
            entity.Property(row => row.Sequence).HasColumnName("sequence");
            entity.Property(row => row.Kind).HasColumnName("kind").HasMaxLength(32)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<AssistantEventKind>()).IsRequired();
            entity.Property(row => row.PayloadJson).HasColumnName("payload_json").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at");
            entity.HasOne<AssistantRunRow>().WithMany().HasForeignKey(row => row.RunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AssistantProposalRow>(entity => {
            entity.ToTable("assistant_proposals");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id");
            entity.Property(row => row.RunId).HasColumnName("run_id");
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.Action).HasColumnName("action").HasMaxLength(32)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<AssistantActionKind>()).IsRequired();
            entity.Property(row => row.Status).HasColumnName("status").HasMaxLength(16)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<AssistantProposalStatus>()).IsRequired();
            entity.Property(row => row.Summary).HasColumnName("summary").IsRequired();
            entity.Property(row => row.TargetsJson).HasColumnName("targets_json").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.ValuesJson).HasColumnName("values_json").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.Result).HasColumnName("result");
            entity.Property(row => row.UndoJson).HasColumnName("undo_json").HasColumnType("jsonb");
            entity.Property(row => row.CreatedAt).HasColumnName("created_at");
            entity.Property(row => row.DecidedAt).HasColumnName("decided_at");
            entity.HasIndex(row => row.RunId);
            entity.HasOne<AssistantRunRow>().WithMany().HasForeignKey(row => row.RunId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UserRow>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SubtitleCueRow>(entity => {
            entity.ToTable("subtitle_cues");
            entity.HasKey(row => new { row.SubtitleId, row.Ordinal });
            entity.Property(row => row.SubtitleId).HasColumnName("subtitle_id");
            entity.Property(row => row.Ordinal).HasColumnName("ordinal");
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.StartSeconds).HasColumnName("start_seconds");
            entity.Property(row => row.EndSeconds).HasColumnName("end_seconds");
            entity.Property(row => row.Text).HasColumnName("text").IsRequired();
            entity.Property(row => row.Language).HasColumnName("language").HasMaxLength(32).IsRequired();
            // The stored "search" tsvector column and its GIN index are created by the AddAssistant
            // migration's SQL and read only by raw full-text queries, so they stay out of the EF model.
            entity.HasIndex(row => new { row.EntityId, row.StartSeconds });
            entity.HasOne<EntitySubtitleRow>().WithMany().HasForeignKey(row => row.SubtitleId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SubtitleCueIndexRow>(entity => {
            entity.ToTable("subtitle_cue_indexes");
            entity.HasKey(row => row.SubtitleId);
            entity.Property(row => row.SubtitleId).HasColumnName("subtitle_id");
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.SourceLength).HasColumnName("source_length");
            entity.Property(row => row.SourceModifiedAt).HasColumnName("source_modified_at");
            entity.Property(row => row.CueCount).HasColumnName("cue_count");
            entity.Property(row => row.Unreadable).HasColumnName("unreadable");
            entity.Property(row => row.IndexedAt).HasColumnName("indexed_at");
            entity.HasOne<EntitySubtitleRow>().WithMany().HasForeignKey(row => row.SubtitleId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
