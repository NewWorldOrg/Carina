using Carina.Domain.Encodings;
using Carina.Domain.Recordings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class EncodeAutoRunConfiguration : IEntityTypeConfiguration<EncodeAutoRun>
{
    public const string TableName = "encode_auto_run";

    public const string SingleRowCheck = "ck_encode_auto_run_single_row";

    public const string CoresCheck = "ck_encode_auto_run_cores";

    public const string CodecCheck = "ck_encode_auto_run_codec";

    public const string EncoderCheck = "ck_encode_auto_run_encoder";

    public const string ResolutionCheck = "ck_encode_auto_run_resolution";

    public const string DeinterlaceCheck = "ck_encode_auto_run_deinterlace";

    public const string OutputRootCheck = "ck_encode_auto_run_output_root";

    public void Configure(EntityTypeBuilder<EncodeAutoRun> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint(SingleRowCheck, $"id = {EncodeAutoRun.TheOnlyRow}");
            table.HasCheckConstraint(
                CoresCheck,
                $"most_cores >= {EncodeAutoRun.FewestCores} AND most_cores <= {EncodeAutoRun.MostCoresAnyMachineHas}");
            table.HasCheckConstraint(CodecCheck, $"codec IS NULL OR codec IN ({EncodeVocabulary.Of<EncodeCodec>()})");
            table.HasCheckConstraint(EncoderCheck, $"encoder IS NULL OR encoder IN ({EncodeVocabulary.Of<EncodeEncoderChoice>()})");
            table.HasCheckConstraint(
                ResolutionCheck,
                $"resolution IS NULL OR resolution IN ({EncodeVocabulary.Of<EncodeResolution>()})");
            table.HasCheckConstraint(
                DeinterlaceCheck,
                $"deinterlace IS NULL OR deinterlace IN ({EncodeVocabulary.Of<Deinterlace>()})");
            table.HasCheckConstraint(
                OutputRootCheck,
                $"output_root IS NULL OR ({EncodeVocabulary.ASingleName("output_root")})");
        });

        builder.HasKey(autoRun => autoRun.Id);

        builder.Property(autoRun => autoRun.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(autoRun => autoRun.Automatically).IsRequired();

        builder.Property(autoRun => autoRun.MostCores).IsRequired();

        builder.Property(autoRun => autoRun.Codec).HasConversion<string>().HasMaxLength(32);
        builder.Property(autoRun => autoRun.Encoder).HasConversion<string>().HasMaxLength(32);
        builder.Property(autoRun => autoRun.Resolution).HasConversion<string>().HasMaxLength(32);
        builder.Property(autoRun => autoRun.Deinterlace).HasConversion<string>().HasMaxLength(32);

        builder.Property(autoRun => autoRun.OutputRoot)
            .HasConversion(root => root!.Value, value => new OutputRoot(value))
            .HasMaxLength(OutputRoot.MaxLength);

        builder.Ignore(autoRun => autoRun.Chosen);

        builder.Property(autoRun => autoRun.UpdatedAt).IsRequired();
    }
}
