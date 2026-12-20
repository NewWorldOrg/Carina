using Carina.Domain.Encodings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class EncodeQualityMeasurementConfiguration : IEntityTypeConfiguration<EncodeQualityMeasurement>
{
    public const string TableName = "encode_quality_measurement";

    public const string CaseIndexName = "ix_encode_quality_measurement_case";

    public const string VocabularyCheck = "ck_encode_quality_measurement_vocabulary";

    public const string VersionCheck = "ck_encode_quality_measurement_ffmpeg_version";

    public const string ResultCheck = "ck_encode_quality_measurement_result";

    public const string ReasonCheck = "ck_encode_quality_measurement_reason";

    public const string RevisionCheck = "ck_encode_quality_measurement_revision";

    public const string CoresCheck = "ck_encode_quality_measurement_cores";

    public void Configure(EntityTypeBuilder<EncodeQualityMeasurement> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint(
                VocabularyCheck,
                $"""
                outcome IN ({EncodeVocabulary.Of<EncodeQualityOutcome>()})
                AND encoder IN ({EncodeVocabulary.Of<EncodeEncoder>()})
                AND codec IN ({EncodeVocabulary.Of<EncodeCodec>()})
                AND resolution IN ({EncodeVocabulary.Of<EncodeResolution>()})
                AND deinterlace IN ({EncodeVocabulary.Of<Deinterlace>()})
                """);
            table.HasCheckConstraint(VersionCheck, "btrim(ffmpeg_version) = ffmpeg_version AND length(ffmpeg_version) > 0");
            table.HasCheckConstraint(
                ResultCheck,
                $"""
                (outcome = '{nameof(EncodeQualityOutcome.Measured)}'
                    AND quantiser IS NOT NULL
                    AND quantiser BETWEEN {EncodeQualitySearch.Finest} AND {EncodeQualitySearch.Coarsest}
                    AND first_delta IS NOT NULL
                    AND second_delta IS NOT NULL
                    AND size_ratio IS NOT NULL
                    AND size_ratio > 0
                    AND seconds_per_minute IS NOT NULL
                    AND seconds_per_minute >= 0)
                OR (outcome <> '{nameof(EncodeQualityOutcome.Measured)}'
                    AND quantiser IS NULL
                    AND first_delta IS NULL
                    AND second_delta IS NULL
                    AND size_ratio IS NULL
                    AND seconds_per_minute IS NULL)
                """);
            table.HasCheckConstraint(
                ReasonCheck,
                $"""
                (outcome = '{nameof(EncodeQualityOutcome.Failed)}'
                    AND reason IS NOT NULL
                    AND reason IN ({string.Join(", ", EncodeQualityReasons.OfAFailure.Select(reason => $"'{reason}'"))}))
                OR (outcome = '{nameof(EncodeQualityOutcome.Measured)}'
                    AND (reason IS NULL OR reason = '{nameof(EncodeQualityReason.BelowTheBaseline)}'))
                OR (outcome NOT IN ('{nameof(EncodeQualityOutcome.Failed)}', '{nameof(EncodeQualityOutcome.Measured)}')
                    AND reason IS NULL)
                """);
            table.HasCheckConstraint(RevisionCheck, $"revision >= {EncodeQualityCase.FirstRevision}");
            table.HasCheckConstraint(
                CoresCheck,
                $"cores IS NULL OR (cores >= 1 AND outcome = '{nameof(EncodeQualityOutcome.Measured)}')");
        });

        builder.HasKey(measurement => measurement.Id);

        builder.Property(measurement => measurement.Id)
            .HasConversion(id => id.Value, value => new EncodeQualityMeasurementId(value))
            .HasColumnName("id");

        builder.Property(measurement => measurement.MeasuredAt).IsRequired();
        builder.Property(measurement => measurement.FfmpegVersion).HasMaxLength(EncodeQualityCase.LongestVersion).IsRequired();
        builder.Property(measurement => measurement.Encoder).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(measurement => measurement.Codec).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(measurement => measurement.Resolution).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(measurement => measurement.Deinterlace).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(measurement => measurement.Outcome).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(measurement => measurement.Revision).IsRequired();
        builder.Property(measurement => measurement.Reason).HasConversion<string>().HasMaxLength(32);
        builder.Property(measurement => measurement.Quantiser);
        builder.Property(measurement => measurement.FirstDelta).HasColumnType("double precision");
        builder.Property(measurement => measurement.SecondDelta).HasColumnType("double precision");
        builder.Property(measurement => measurement.SizeRatio).HasColumnType("double precision");
        builder.Property(measurement => measurement.SecondsPerMinute).HasColumnType("double precision");
        builder.Property(measurement => measurement.Cores);

        builder.Ignore(measurement => measurement.Case);
        builder.Ignore(measurement => measurement.Deltas);

        builder.HasIndex(measurement => new
        {
            measurement.FfmpegVersion,
            measurement.Revision,
            measurement.Encoder,
            measurement.Codec,
            measurement.Resolution,
            measurement.Deinterlace,
            measurement.MeasuredAt,
        })
            .HasDatabaseName(CaseIndexName);
    }
}
