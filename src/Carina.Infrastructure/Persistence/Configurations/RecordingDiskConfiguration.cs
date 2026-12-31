using Carina.Domain.Recordings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class RecordingDiskConfiguration : IEntityTypeConfiguration<RecordingDisk>
{
    public const string TableName = "recording_disk";

    public const string NameCheck = "ck_recording_disk_name";

    public const string FixedCheck = "ck_recording_disk_fixed";

    public const string FolderIndexName = "ux_recording_disk_folder";

    public const string FixedIndexName = "ux_recording_disk_fixed";

    public void Configure(EntityTypeBuilder<RecordingDisk> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint(NameCheck, EncodeVocabulary.ASingleName("name"));
            table.HasCheckConstraint(FixedCheck, "NOT fixed OR in_use");
        });

        builder.HasKey(disk => disk.Name);

        builder.Property(disk => disk.Name)
            .HasConversion(name => name.Value, value => new OutputRoot(value))
            .HasColumnName("name")
            .HasMaxLength(OutputRoot.MaxLength);

        builder.Property(disk => disk.Folder)
            .HasConversion(folder => folder!.Value, value => new DiskFolder(value))
            .HasColumnName("folder")
            .HasMaxLength(DiskFolder.MaxLength);

        builder.Property(disk => disk.InUse).HasColumnName("in_use").IsRequired();

        builder.Property(disk => disk.Fixed).HasColumnName("fixed").HasDefaultValue(false).IsRequired();

        builder.Property(disk => disk.ChangedAt).HasColumnName("changed_at").IsRequired();

        builder.HasIndex(disk => disk.Folder).IsUnique().HasDatabaseName(FolderIndexName);

        builder.HasIndex(disk => disk.Fixed).IsUnique().HasFilter("fixed").HasDatabaseName(FixedIndexName);
    }
}
