using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class RecordingHearingConfiguration : IEntityTypeConfiguration<RecordingHearing>
{
    public const string TableName = "segment_hearing";

    public void Configure(EntityTypeBuilder<RecordingHearing> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint("ck_segment_hearing_rules_version", "rules_version >= 1");
            table.HasCheckConstraint("ck_segment_hearing_model", "model <> ''");
            table.HasCheckConstraint("ck_segment_hearing_words_at", "words_at <= finished_at");
            table.HasCheckConstraint("ck_segment_hearing_failed_places", "failed_places >= 0");
        });

        builder.HasKey(hearing => hearing.RecordingId);

        builder.Property(hearing => hearing.RecordingId)
            .HasConversion(id => id.Value, value => new RecordingId(value))
            .HasColumnName("recording_id")
            .ValueGeneratedNever();

        builder.Property(hearing => hearing.RulesVersion).HasColumnName("rules_version").IsRequired();
        builder.Property(hearing => hearing.Model).HasColumnName("model").HasMaxLength(HeardWords.ModelMaxLength).IsRequired();
        builder.Property(hearing => hearing.WordsAt).HasColumnName("words_at");
        builder.Property(hearing => hearing.FinishedAt).HasColumnName("finished_at").IsRequired();
        builder.Property(hearing => hearing.DetectedAt).HasColumnName("detected_at").IsRequired();
        builder.Property(hearing => hearing.FailedPlaces).HasColumnName("failed_places").IsRequired();
    }
}
