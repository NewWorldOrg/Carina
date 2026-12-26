using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class HeardWordsConfiguration : IEntityTypeConfiguration<HeardWords>
{
    public const string TableName = "segment_heard_words";

    public void Configure(EntityTypeBuilder<HeardWords> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint("ck_segment_heard_words_place", "starts >= interval '0' AND ends > starts");
            table.HasCheckConstraint("ck_segment_heard_words_model", "model <> ''");
        });

        builder.HasKey(words => new { words.RecordingId, words.Starts, words.Ends, words.Model });

        builder.Property(words => words.RecordingId)
            .HasConversion(id => id.Value, value => new RecordingId(value))
            .HasColumnName("recording_id");

        builder.Property(words => words.Starts).HasColumnName("starts");
        builder.Property(words => words.Ends).HasColumnName("ends");
        builder.Property(words => words.Model).HasColumnName("model").HasMaxLength(HeardWords.ModelMaxLength);
        builder.Property(words => words.Text).HasColumnName("text").IsRequired();
        builder.Property(words => words.HeardAt).HasColumnName("heard_at").IsRequired();
        builder.Ignore(words => words.Place);
    }
}
