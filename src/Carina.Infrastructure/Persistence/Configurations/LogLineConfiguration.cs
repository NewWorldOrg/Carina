using Carina.Domain.Logs;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class LogLineConfiguration : IEntityTypeConfiguration<LogLine>
{
    public const string TableName = "log_line";

    public const string SourceCheck = "ck_log_line_source";

    public const string LevelCheck = "ck_log_line_level";

    public const string NewestIndexName = "ix_log_line_id_desc";

    public const string LevelIndexName = "ix_log_line_level_id_desc";

    public const string SourceIndexName = "ix_log_line_source_id_desc";

    public const string SubjectsIndexName = "ix_log_line_subjects";

    public void Configure(EntityTypeBuilder<LogLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint(SourceCheck, $"source IN ({LogVocabulary.Of<LogSource>()})");
            table.HasCheckConstraint(LevelCheck, $"level IN ({LogVocabulary.Of<LogLevel>()})");
        });

        builder.HasKey(line => line.Id);

        builder.Property(line => line.Id)
            .HasColumnName("id")
            .UseIdentityByDefaultColumn();

        builder.Property(line => line.WrittenAt).IsRequired();

        builder.Property(line => line.Source)
            .HasConversion<string>()
            .HasColumnType("text")
            .IsRequired();

        builder.Property(line => line.Level)
            .HasConversion<string>()
            .HasColumnType("text")
            .IsRequired();

        builder.Property(line => line.Category).HasColumnType("text").IsRequired();

        builder.Property(line => line.Message).HasColumnType("text").IsRequired();

        builder.Property(line => line.Exception).HasColumnType("text");

        builder.Property(line => line.Subjects)
            .HasConversion(
                subjects => LogVocabulary.Written(subjects!),
                stored => LogVocabulary.Read(stored),
                Compared())
            .HasColumnName("subjects")
            .HasColumnType("jsonb");

        builder.HasIndex(line => line.Id)
            .IsDescending()
            .HasDatabaseName(NewestIndexName);

        builder.HasIndex(line => new { line.Level, line.Id })
            .IsDescending(false, true)
            .HasDatabaseName(LevelIndexName);

        builder.HasIndex(line => new { line.Source, line.Id })
            .IsDescending(false, true)
            .HasDatabaseName(SourceIndexName);

        builder.HasIndex(line => line.Subjects)
            .HasMethod("gin")
            .HasDatabaseName(SubjectsIndexName);
    }

    private static ValueComparer<IReadOnlyList<LogSubject>?> Compared()
        => new(
            (left, right) => left == null ? right == null : right != null && left.SequenceEqual(right),
            list => list == null ? 0 : list.Aggregate(0, (carried, item) => HashCode.Combine(carried, item)),
            list => list == null ? null : list.ToList());
}
