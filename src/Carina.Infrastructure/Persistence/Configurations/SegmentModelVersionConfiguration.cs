using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class SegmentModelVersionConfiguration : IEntityTypeConfiguration<SegmentModelVersion>
{
    public const string TableName = "segment_model_version";

    public void Configure(EntityTypeBuilder<SegmentModelVersion> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint("ck_segment_model_version_number", $"number >= {SegmentModelVersion.FirstNumber}");
            table.HasCheckConstraint("ck_segment_model_version_model", "jsonb_typeof(model) = 'object'");
        });
        builder.HasKey(version => version.Number);

        builder.Property(version => version.Number)
            .HasColumnName("number")
            .ValueGeneratedNever();

        builder.Property(version => version.MadeAt).IsRequired();

        builder.Property(version => version.Model)
            .HasConversion(model => SegmentJson.Written(model!), stored => SegmentJson.Model(stored), SegmentJson.ComparedAsWritten<AdoptedModel>(SegmentJson.Written))
            .HasColumnName("model")
            .HasColumnType("jsonb");
    }
}
