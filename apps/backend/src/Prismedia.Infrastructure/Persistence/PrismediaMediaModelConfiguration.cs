using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Persistence;

internal static partial class PrismediaModelConfiguration {
    private static void ConfigureMediaDetails(ModelBuilder modelBuilder) {
        modelBuilder.Entity<VideoSeriesDetailRow>(entity => {
            entity.ToTable("video_series_details");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.Status).HasColumnName("status");
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<VideoSeriesDetailRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GalleryDetailRow>(entity => {
            entity.ToTable("gallery_details");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.GalleryType)
                .HasColumnName("gallery_type")
                .HasMaxLength(64)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<GalleryType>());
            entity.Property(row => row.CoverImageEntityId).HasColumnName("cover_image_entity_id");
            entity.Property(row => row.PreserveContainer).HasColumnName("preserve_container").HasDefaultValue(false);
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<GalleryDetailRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        ConfigureBooks(modelBuilder);
        ConfigureComics(modelBuilder);
        ConfigureAudio(modelBuilder);
        ConfigureImages(modelBuilder);
    }

    private static void ConfigureComics(ModelBuilder modelBuilder) {
        modelBuilder.Entity<ComicSeriesDetailRow>(entity => {
            entity.ToTable("comic_series_details");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.Status).HasColumnName("status").HasMaxLength(64);
            entity.HasOne<EntityRow>()
                .WithOne()
                .HasForeignKey<ComicSeriesDetailRow>(row => row.EntityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ComicInstallmentDetailRow>(entity => {
            entity.ToTable("comic_installment_details");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.InstallmentKind)
                .HasColumnName("installment_kind")
                .HasMaxLength(32)
                .HasConversion(
                    value => value.ToCode(),
                    value => value.DecodeAs<ComicInstallmentKind>())
                .IsRequired();
            entity.Property(row => row.PageCount)
                .HasColumnName("page_count")
                .HasDefaultValue(0)
                .IsRequired();
            entity.HasOne<EntityRow>()
                .WithOne()
                .HasForeignKey<ComicInstallmentDetailRow>(row => row.EntityId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureBooks(ModelBuilder modelBuilder) {
        modelBuilder.Entity<BookDetailRow>(entity => {
            entity.ToTable("book_details");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.BookType)
                .HasColumnName("book_type")
                .HasMaxLength(64)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<BookType>());
            entity.Property(row => row.Format)
                .HasColumnName("format")
                .HasMaxLength(64)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<BookFormat>());
            entity.Property(row => row.SourceTier)
                .HasColumnName("source_tier")
                .HasMaxLength(32)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<BookSourceTier>())
                .HasDefaultValue(BookSourceTier.Unknown)
                .IsRequired();
            entity.Property(row => row.PageCount).HasColumnName("page_count");
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<BookDetailRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BookChapterDetailRow>(entity => {
            entity.ToTable("book_chapter_details");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.PageCount).HasColumnName("page_count");
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<BookChapterDetailRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BookChapterAudioMappingRow>(entity => {
            entity.ToTable("book_chapter_audio_mappings");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.BookId).HasColumnName("book_id");
            entity.Property(row => row.ReadableChapterKey)
                .HasColumnName("readable_chapter_key")
                .HasMaxLength(2048)
                .IsRequired();
            entity.Property(row => row.AudioTrackEntityId).HasColumnName("audio_track_entity_id");
            entity.Property(row => row.AudioMarkerId).HasColumnName("audio_marker_id");
            entity.Property(row => row.Origin)
                .HasColumnName("origin")
                .HasMaxLength(32)
                .HasConversion(value => value.ToCode(), value => value.DecodeAs<BookChapterMappingOrigin>())
                .HasDefaultValue(BookChapterMappingOrigin.Manual)
                .IsRequired();
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.HasIndex(row => new { row.BookId, row.ReadableChapterKey }).IsUnique();
            entity.HasIndex(row => new { row.BookId, row.AudioTrackEntityId })
                .IsUnique()
                .HasFilter("audio_marker_id IS NULL")
                .HasDatabaseName("UX_book_chapter_audio_mappings_whole_track");
            entity.HasIndex(row => new { row.BookId, row.AudioTrackEntityId, row.AudioMarkerId })
                .IsUnique()
                .HasFilter("audio_marker_id IS NOT NULL")
                .HasDatabaseName("UX_book_chapter_audio_mappings_marker");
            entity.HasOne<EntityRow>()
                .WithMany()
                .HasForeignKey(row => row.BookId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<EntityRow>()
                .WithMany()
                .HasForeignKey(row => row.AudioTrackEntityId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<EntityMarkerRow>()
                .WithMany()
                .HasForeignKey(row => row.AudioMarkerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BookReadingChapterRow>(entity => {
            entity.ToTable("book_reading_chapters");
            entity.HasKey(row => new { row.BookId, row.ChapterKey });
            entity.Property(row => row.BookId).HasColumnName("book_id");
            entity.Property(row => row.ChapterKey)
                .HasColumnName("chapter_key")
                .HasMaxLength(2048)
                .IsRequired();
            entity.Property(row => row.Title).HasColumnName("title").IsRequired();
            entity.Property(row => row.Depth).HasColumnName("depth");
            entity.Property(row => row.DisplayOrder).HasColumnName("display_order");
            entity.Property(row => row.SectionIndex).HasColumnName("section_index");
            entity.Property(row => row.StartFraction).HasColumnName("start_fraction");
            entity.Property(row => row.EndFraction).HasColumnName("end_fraction");
            entity.HasIndex(row => new { row.BookId, row.DisplayOrder });
            entity.HasOne<EntityRow>()
                .WithMany()
                .HasForeignKey(row => row.BookId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BookContentStateRow>(entity => {
            entity.ToTable("book_content_states");
            entity.HasKey(row => row.BookId);
            entity.Property(row => row.BookId).HasColumnName("book_id");
            entity.Property(row => row.SourceSignature).HasColumnName("source_signature").HasMaxLength(256);
            entity.Property(row => row.MappingSignature).HasColumnName("mapping_signature").HasMaxLength(256);
            entity.Property(row => row.RefreshedAt).HasColumnName("refreshed_at");
            entity.HasOne<EntityRow>()
                .WithOne()
                .HasForeignKey<BookContentStateRow>(row => row.BookId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureAudio(ModelBuilder modelBuilder) {
        modelBuilder.Entity<AudioTrackDetailRow>(entity => {
            entity.ToTable("audio_track_details");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.EmbeddedArtist).HasColumnName("embedded_artist");
            entity.Property(row => row.EmbeddedAlbum).HasColumnName("embedded_album");
            entity.Property(row => row.SectionLabel).HasColumnName("section_label");
            entity.Property(row => row.SectionOrder).HasColumnName("section_order").HasDefaultValue(0);
            entity.Property(row => row.EmbeddedTitle).HasColumnName("embedded_title");
            entity.Property(row => row.EmbeddedTrackNumber).HasColumnName("embedded_track_number");
            entity.Property(row => row.TagsRecordedAt).HasColumnName("tags_recorded_at");
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<AudioTrackDetailRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureImages(ModelBuilder modelBuilder) {
        modelBuilder.Entity<ImageDetailRow>(entity => {
            entity.ToTable("image_details");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.TakenAtLocal).HasColumnName("taken_at_local").HasColumnType("timestamp without time zone");
            entity.Property(row => row.UtcOffsetMinutes).HasColumnName("utc_offset_minutes");
            entity.Property(row => row.DateSource)
                .HasColumnName("date_source")
                .HasConversion(
                    value => value == null ? null : value.Value.ToCode(),
                    value => value == null ? null : value.DecodeAs<PhotoDateSource>())
                .HasMaxLength(32);
            entity.Property(row => row.CameraMake).HasColumnName("camera_make").HasMaxLength(PhotoMetadata.MaximumNameLength);
            entity.Property(row => row.CameraModel).HasColumnName("camera_model").HasMaxLength(PhotoMetadata.MaximumNameLength);
            entity.Property(row => row.LensModel).HasColumnName("lens_model").HasMaxLength(PhotoMetadata.MaximumNameLength);
            entity.Property(row => row.Aperture).HasColumnName("aperture");
            entity.Property(row => row.ExposureSeconds).HasColumnName("exposure_seconds");
            entity.Property(row => row.Iso).HasColumnName("iso");
            entity.Property(row => row.FocalLengthMm).HasColumnName("focal_length_mm");
            entity.Property(row => row.FocalLength35Mm).HasColumnName("focal_length_35mm");
            entity.Property(row => row.Latitude).HasColumnName("latitude");
            entity.Property(row => row.Longitude).HasColumnName("longitude");
            entity.Property(row => row.AltitudeMeters).HasColumnName("altitude_meters");
            entity.Property(row => row.IsPlaceManual).HasColumnName("is_place_manual");
            entity.Property(row => row.IsScreenshot).HasColumnName("is_screenshot");
            entity.Property(row => row.ReaderVersion).HasColumnName("reader_version");
            entity.Property(row => row.ReadAt).HasColumnName("read_at");
            entity.HasIndex(row => row.TakenAtLocal);
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<ImageDetailRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PhotoAnalysisRow>(entity => {
            entity.ToTable("photo_analyses");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.Signature).HasColumnName("signature").HasMaxLength(PhotoSignature.Length);
            entity.Property(row => row.Sharpness).HasColumnName("sharpness");
            entity.Property(row => row.AnalyzerVersion).HasColumnName("analyzer_version");
            entity.Property(row => row.AnalyzedAt).HasColumnName("analyzed_at");
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<PhotoAnalysisRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PhotoReviewRow>(entity => {
            entity.ToTable("photo_reviews");
            entity.HasKey(row => row.EntityId);
            entity.Property(row => row.EntityId).HasColumnName("entity_id");
            entity.Property(row => row.KeptAt).HasColumnName("kept_at");
            entity.Property(row => row.ComparedAt).HasColumnName("compared_at");
            entity.HasOne<EntityRow>().WithOne().HasForeignKey<PhotoReviewRow>(row => row.EntityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PhotoTripDismissalRow>(entity => {
            entity.ToTable("photo_trip_dismissals");
            entity.HasKey(row => new { row.UserId, row.FirstDay, row.LastDay });
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.FirstDay).HasColumnName("first_day");
            entity.Property(row => row.LastDay).HasColumnName("last_day");
            entity.HasOne<UserRow>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PhotoTripNameRow>(entity => {
            entity.ToTable("photo_trip_names");
            entity.HasKey(row => new { row.UserId, row.FirstDay, row.LastDay });
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.FirstDay).HasColumnName("first_day");
            entity.Property(row => row.LastDay).HasColumnName("last_day");
            entity.Property(row => row.Name).HasColumnName("name").HasMaxLength(PlaceName.MaximumLength);
            entity.HasOne<UserRow>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TownNameRow>(entity => {
            entity.ToTable("town_names");
            entity.HasKey(row => new { row.Country, row.Region, row.Town });
            entity.Property(row => row.Country).HasColumnName("country");
            entity.Property(row => row.Region).HasColumnName("region");
            entity.Property(row => row.Town).HasColumnName("town");
            entity.Property(row => row.Name).HasColumnName("name").HasMaxLength(PlaceName.MaximumLength);
        });

        modelBuilder.Entity<PhotoBackupFolderRow>(entity => {
            entity.ToTable("photo_backup_folders");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(row => row.LibraryRootId).HasColumnName("library_root_id");
            entity.Property(row => row.Path).HasColumnName("path");
            entity.Property(row => row.LastBackupAt).HasColumnName("last_backup_at");
            entity.HasIndex(row => new { row.LibraryRootId, row.Path }).IsUnique();
            entity.HasOne<LibraryRootRow>().WithMany().HasForeignKey(row => row.LibraryRootId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
