using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Capabilities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Persistence;

internal static partial class PrismediaModelConfiguration {
    #region Actions - Capability Model

    private static void ConfigureEntityCapabilities(ModelBuilder modelBuilder) {
        modelBuilder.Entity<EntityVisualFilterRow>(entity => {
            entity.ToTable("entity_visual_filters", table => table.HasCheckConstraint(
                "ck_entity_visual_filter_ranges",
                "shadows BETWEEN -100 AND 100 AND brightness BETWEEN -100 AND 100 AND contrast BETWEEN -100 AND 100 " +
                "AND saturation BETWEEN -100 AND 100 AND warmth BETWEEN -100 AND 100 AND hue BETWEEN -180 AND 180"));
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.Shadows).HasColumnName("shadows");
            entity.Property(row => row.Brightness).HasColumnName("brightness");
            entity.Property(row => row.Contrast).HasColumnName("contrast");
            entity.Property(row => row.Saturation).HasColumnName("saturation");
            entity.Property(row => row.Warmth).HasColumnName("warmth");
            entity.Property(row => row.Hue).HasColumnName("hue");
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<EntityVisualFilterRow>(row => row.EntityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EntityDescriptionRow>(entity => {
            entity.ToTable("entity_descriptions");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.Value).HasColumnName("value").IsRequired();
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<EntityDescriptionRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserEntityStateRow>(entity => {
            entity.ToTable("user_entity_states");
            entity.HasKey(row => new { row.UserId, row.EntityId });
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.IsFavorite).HasColumnName("is_favorite");
            entity.Property(row => row.FavoritedAt).HasColumnName("favorited_at");
            entity.Property(row => row.RatingValue).HasColumnName("rating_value");
            entity.Property(row => row.AccessCount).HasColumnName("access_count");
            entity.Property(row => row.CompletionCount).HasColumnName("completion_count");
            entity.Property(row => row.SkipCount).HasColumnName("skip_count");
            entity.Property(row => row.ActiveSeconds).HasColumnName("active_seconds");
            entity.Property(row => row.ResumeSeconds).HasColumnName("resume_seconds");
            entity.Property(row => row.LastAccessedAt).HasColumnName("last_accessed_at");
            entity.Property(row => row.ContinueDismissedAt).HasColumnName("continue_dismissed_at");
            entity.Property(row => row.LastActiveAt).HasColumnName("last_active_at");
            entity.Property(row => row.CompletedAt).HasColumnName("completed_at");
            entity.Property(row => row.ProgressCurrentEntityId).HasColumnName("progress_current_entity_id");
            entity.Property(row => row.ProgressUnit).HasColumnName("progress_unit").HasMaxLength(64).IsRequired();
            entity.Property(row => row.ProgressIndex).HasColumnName("progress_index");
            entity.Property(row => row.ProgressTotal).HasColumnName("progress_total");
            entity.Property(row => row.ProgressMode).HasColumnName("progress_mode").HasMaxLength(64);
            entity.Property(row => row.ProgressLocation).HasColumnName("progress_location");
            entity.Property(row => row.ProgressCompletedAt).HasColumnName("progress_completed_at");
            entity.Property(row => row.ProgressUpdatedAt).HasColumnName("progress_updated_at");
            entity.Property(row => row.ProgressConsumedCount).HasColumnName("progress_consumed_count");
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            // Resume shelves: one user's consumption ordered by the latest real activity.
            entity.HasIndex(row => new { row.UserId, row.LastActiveAt })
                .HasFilter("last_active_at IS NOT NULL");
            entity.HasIndex(row => new { row.UserId, row.IsFavorite })
                .HasFilter("is_favorite");
            entity.HasIndex(row => row.EntityId);
            entity.HasOne<UserRow>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.ProgressCurrentEntityId).OnDelete(DeleteBehavior.SetNull);
            entity.ToTable(table => table.HasCheckConstraint("ck_user_entity_states_progress_bounds", "progress_index >= 0 AND progress_total >= 0"));
        });

        modelBuilder.Entity<UserProgressCheckpointRow>(entity => {
            entity.ToTable("user_progress_checkpoints");
            entity.HasKey(row => new { row.UserId, row.EntityId, row.Modality });
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.Modality)
                .HasColumnName("modality")
                .HasMaxLength(32)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<ConsumptionModality>());
            entity.Property(row => row.PositionEntityId).HasColumnName("position_entity_id");
            entity.Property(row => row.Unit)
                .HasColumnName("unit")
                .HasMaxLength(64)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<ProgressUnit>())
                .IsRequired();
            entity.Property(row => row.Index).HasColumnName("index");
            entity.Property(row => row.Total).HasColumnName("total");
            entity.Property(row => row.OffsetSeconds).HasColumnName("offset_seconds");
            entity.Property(row => row.MarkerId).HasColumnName("marker_id");
            entity.Property(row => row.Mode)
                .HasColumnName("mode")
                .HasMaxLength(64)
                .HasConversion(
                    value => value.HasValue ? value.Value.ToCode() : null,
                    value => value == null ? null : value.DecodeAs<ReaderMode>());
            entity.Property(row => row.Location).HasColumnName("location");
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasIndex(row => row.PositionEntityId);
            entity.HasOne<UserEntityStateRow>().WithMany()
                .HasForeignKey(row => new { row.UserId, row.EntityId })
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<EntityRow>().WithMany()
                .HasForeignKey(row => row.PositionEntityId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<EntityMarkerRow>().WithMany()
                .HasForeignKey(row => row.MarkerId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.ToTable(table => table.HasCheckConstraint(
                "ck_user_progress_checkpoints_bounds",
                "\"index\" >= 0 AND total >= 0 AND \"index\" <= total AND (offset_seconds IS NULL OR offset_seconds >= 0)"));
            // Offset-addressed modalities (listening) always carry an offset; nothing else may, and a
            // marker only ever qualifies an offset. The codes come from the modality definitions.
            var offsetModalityCodes = string.Join(", ", ConsumptionModalityDefinition.All
                .Where(definition => definition.AddressesByOffset)
                .Select(definition => $"'{definition.Modality.ToCode()}'"));
            entity.ToTable(table => table.HasCheckConstraint(
                "ck_user_progress_checkpoints_offset",
                $"(modality IN ({offsetModalityCodes})) = (offset_seconds IS NOT NULL) AND (marker_id IS NULL OR offset_seconds IS NOT NULL)"));
        });

        modelBuilder.Entity<EntityConsumptionEventRow>(entity => {
            entity.ToTable("entity_consumption_events");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.Kind)
                .HasColumnName("kind")
                .HasMaxLength(64)
                .IsRequired()
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<ConsumptionEventKind>());
            entity.Property(row => row.OccurredAt).HasColumnName("occurred_at");
            entity.Property(row => row.PositionSeconds).HasColumnName("position_seconds");
            entity.Property(row => row.DurationSeconds).HasColumnName("duration_seconds");
            entity.Property(row => row.SessionId).HasColumnName("session_id").HasMaxLength(128);
            entity.Property(row => row.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(row => row.OccurredAt);
            entity.HasIndex(row => new { row.EntityId, row.OccurredAt });
            entity.HasIndex(row => new { row.Kind, row.OccurredAt });
            entity.HasIndex(row => new { row.UserId, row.OccurredAt });
            entity.HasIndex(row => new { row.UserId, row.EntityId, row.SessionId, row.Kind })
                .IsUnique()
                .HasFilter("session_id IS NOT NULL");
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UserRow>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EntityConsumptionDayRow>(entity => {
            entity.ToTable("entity_consumption_days");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.Kind)
                .HasColumnName("kind")
                .HasMaxLength(64)
                .IsRequired()
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<ConsumptionActivityKind>());
            entity.Property(row => row.ActivityDate).HasColumnName("activity_date");
            entity.Property(row => row.DurationSeconds).HasColumnName("duration_seconds");
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasIndex(row => row.ActivityDate);
            entity.HasIndex(row => new { row.EntityId, row.ActivityDate });
            entity.HasIndex(row => new { row.UserId, row.ActivityDate });
            entity.HasIndex(row => new { row.UserId, row.EntityId, row.Kind, row.ActivityDate }).IsUnique();
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UserRow>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(table => table.HasCheckConstraint(
                "ck_entity_consumption_days_duration",
                "duration_seconds > 0"));
        });

        modelBuilder.Entity<EntityStatRow>(entity => {
            entity.ToTable("entity_stats");
            entity.HasKey(row => new { row.EntityId, row.Code });
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.Code).HasColumnName("code").HasMaxLength(64).IsRequired();
            entity.Property(row => row.Value).HasColumnName("value");
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(table => table.HasCheckConstraint("ck_entity_stats_value", "value >= 0"));
        });

        modelBuilder.Entity<EntityDateRow>(entity => {
            entity.ToTable("entity_dates");
            entity.HasKey(row => new { row.EntityId, row.Code });
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.Code).HasColumnName("code").HasMaxLength(64).IsRequired();
            entity.Property(row => row.Value).HasColumnName("value").HasMaxLength(256).IsRequired();
            entity.Property(row => row.SortableValue).HasColumnName("sortable_value");
            entity.Property(row => row.Precision).HasColumnName("precision").HasMaxLength(32);
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EntityTechnicalRow>(entity => {
            entity.ToTable("entity_technical");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.DurationSeconds).HasColumnName("duration_seconds");
            entity.Property(row => row.Width).HasColumnName("width");
            entity.Property(row => row.Height).HasColumnName("height");
            entity.Property(row => row.FrameRate).HasColumnName("frame_rate");
            entity.Property(row => row.BitRate).HasColumnName("bit_rate");
            entity.Property(row => row.SampleRate).HasColumnName("sample_rate");
            entity.Property(row => row.Channels).HasColumnName("channels");
            entity.Property(row => row.Codec).HasColumnName("codec").HasMaxLength(128);
            entity.Property(row => row.Container).HasColumnName("container").HasMaxLength(128);
            entity.Property(row => row.Format).HasColumnName("format").HasMaxLength(128);
            entity.Property(row => row.ProbeFailedAt).HasColumnName("probe_failed_at");
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<EntityTechnicalRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EntitySourceRow>(entity => {
            entity.ToTable("entity_sources");
            entity.HasKey(row => new { row.EntityId, row.Code });
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.Code).HasColumnName("code").HasMaxLength(64).IsRequired();
            entity.Property(row => row.Value).HasColumnName("value").IsRequired();
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            // Folder-source staleness checks resolve owners by (code, value) — e.g. every movie
            // folder under a root — which otherwise sequential-scans the table on each scan.
            entity.HasIndex(row => new { row.Code, row.Value });
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EntityPositionRow>(entity => {
            entity.ToTable("entity_positions");
            entity.HasKey(row => new { row.EntityId, row.Code });
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.Code).HasColumnName("code").HasMaxLength(64).IsRequired();
            entity.Property(row => row.Value).HasColumnName("value");
            entity.Property(row => row.Label).HasColumnName("label").HasMaxLength(256);
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EntityClassificationRow>(entity => {
            entity.ToTable("entity_classifications");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.Value).HasColumnName("value").HasMaxLength(128);
            entity.Property(row => row.System).HasColumnName("system").HasMaxLength(128);
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<EntityClassificationRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EntityLifetimeRow>(entity => {
            entity.ToTable("entity_lifetimes");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.StartCode).HasColumnName("start_code").HasMaxLength(64);
            entity.Property(row => row.StartValue).HasColumnName("start_value").HasMaxLength(256);
            entity.Property(row => row.StartSortableValue).HasColumnName("start_sortable_value");
            entity.Property(row => row.StartPrecision).HasColumnName("start_precision").HasMaxLength(32);
            entity.Property(row => row.EndCode).HasColumnName("end_code").HasMaxLength(64);
            entity.Property(row => row.EndValue).HasColumnName("end_value").HasMaxLength(256);
            entity.Property(row => row.EndSortableValue).HasColumnName("end_sortable_value");
            entity.Property(row => row.EndPrecision).HasColumnName("end_precision").HasMaxLength(32);
            entity.Property(row => row.Label).HasColumnName("label").HasMaxLength(256);
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<EntityLifetimeRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EntityFileFingerprintRow>(entity => {
            entity.ToTable("entity_file_fingerprints");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.EntityFileId).HasColumnName("entity_file_id");
            entity.Property(row => row.Algorithm).HasColumnName("algorithm").HasMaxLength(64).IsRequired()
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<FingerprintAlgorithm>());
            entity.Property(row => row.Value).HasColumnName("value").IsRequired();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(row => new { row.EntityId, row.Algorithm }).IsUnique();
            entity.HasOne<EntityRow>().WithMany().HasForeignKey(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<EntityFileRow>().WithMany().HasForeignKey(row => row.EntityFileId).OnDelete(DeleteBehavior.SetNull);
        });
    }

    #endregion
}
