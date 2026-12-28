using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class RecordingSightingConfiguration : IEntityTypeConfiguration<RecordingSighting>
{
    public const string TableName = "segment_sighting";

    public void Configure(EntityTypeBuilder<RecordingSighting> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint("ck_segment_sighting_rules_version", "rules_version >= 1");
            table.HasCheckConstraint("ck_segment_sighting_reader_version", "reader_version >= 1");
            table.HasCheckConstraint("ck_segment_sighting_letters_at", "letters_at <= finished_at");
            table.HasCheckConstraint("ck_segment_sighting_failed_places", "failed_places >= 0");
        });

        builder.HasKey(sighting => sighting.RecordingId);

        builder.Property(sighting => sighting.RecordingId)
            .HasConversion(id => id.Value, value => new RecordingId(value))
            .HasColumnName("recording_id")
            .ValueGeneratedNever();

        builder.Property(sighting => sighting.RulesVersion).HasColumnName("rules_version").IsRequired();
        builder.Property(sighting => sighting.ReaderVersion).HasColumnName("reader_version").IsRequired();
        builder.Property(sighting => sighting.LettersAt).HasColumnName("letters_at");
        builder.Property(sighting => sighting.FinishedAt).HasColumnName("finished_at").IsRequired();
        builder.Property(sighting => sighting.DetectedAt).HasColumnName("detected_at").IsRequired();
        builder.Property(sighting => sighting.FailedPlaces).HasColumnName("failed_places").IsRequired();
    }
}
