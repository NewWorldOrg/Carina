using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class SegmentLearningRoundConfiguration : IEntityTypeConfiguration<SegmentLearningRound>
{
    public const string TableName = "segment_learning_round";

    private const string Stopped = nameof(SegmentTrainingOutcome.Stopped);

    private const string Adopted = nameof(SegmentTrainingOutcome.Adopted);

    private const string WentBack = nameof(SegmentTrainingOutcome.WentBack);

    public void Configure(EntityTypeBuilder<SegmentLearningRound> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint(
                "ck_segment_learning_round_outcome",
                $"outcome IN ({SegmentVocabulary.Names<SegmentTrainingOutcome>()}) AND outcome <> '{Stopped}'");
            table.HasCheckConstraint(
                "ck_segment_learning_round_version",
                $"(version IS NOT NULL) = (outcome IN ('{Adopted}', '{WentBack}')) AND (version IS NULL OR version >= {SegmentModelVersion.FirstNumber})");
            table.HasCheckConstraint("ck_segment_learning_round_figures", "jsonb_typeof(figures) = 'object'");
        });
        builder.HasKey(round => round.Day);

        builder.Property(round => round.Day)
            .HasColumnName("day")
            .HasColumnType("date")
            .ValueGeneratedNever();

        builder.Property(round => round.TakenAt).IsRequired();

        builder.Property(round => round.Outcome)
            .HasColumnName("outcome")
            .HasConversion<string>()
            .HasMaxLength(SegmentVocabulary.NameLength)
            .IsRequired();

        builder.Property(round => round.Version).HasColumnName("version");

        builder.Property(round => round.Figures)
            .HasConversion(figures => SegmentJson.Written(figures!), stored => SegmentJson.Figures(stored), SegmentJson.ComparedAsWritten<LearningFigures>(SegmentJson.Written))
            .HasColumnName("figures")
            .HasColumnType("jsonb");
    }
}
