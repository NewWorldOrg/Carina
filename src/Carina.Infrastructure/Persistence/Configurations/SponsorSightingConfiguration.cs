using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class SponsorSightingConfiguration : IEntityTypeConfiguration<SponsorSighting>
{
    public const string TableName = "segment_sponsor_sighting";

    public void Configure(EntityTypeBuilder<SponsorSighting> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint("ck_segment_sponsor_sighting_place", "starts >= interval '0' AND ends > starts");
            table.HasCheckConstraint("ck_segment_sponsor_sighting_reader_version", "reader_version >= 1");
        });

        builder.HasKey(sighting => new { sighting.RecordingId, sighting.Starts, sighting.Ends, sighting.ReaderVersion });

        builder.Property(sighting => sighting.RecordingId)
            .HasConversion(id => id.Value, value => new RecordingId(value))
            .HasColumnName("recording_id");

        builder.Property(sighting => sighting.Starts).HasColumnName("starts");
        builder.Property(sighting => sighting.Ends).HasColumnName("ends");
        builder.Property(sighting => sighting.ReaderVersion).HasColumnName("reader_version");
        builder.Property(sighting => sighting.ShowsSponsors).HasColumnName("shows_sponsors").IsRequired();
        builder.Property(sighting => sighting.SeenAt).HasColumnName("seen_at").IsRequired();
        builder.Ignore(sighting => sighting.Place);
    }
}
