using Carina.Domain.Logs;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class LogSettingsConfiguration : IEntityTypeConfiguration<LogSettings>
{
    public const string TableName = "log_settings";

    public const string SingleRowCheck = "ck_log_settings_single_row";

    public const string RetentionCheck = "ck_log_settings_retention_days";

    public void Configure(EntityTypeBuilder<LogSettings> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint(SingleRowCheck, $"id = {LogSettings.TheOnlyRow}");
            table.HasCheckConstraint(
                RetentionCheck,
                $"retention_days IS NULL OR retention_days IN ({string.Join(", ", LogSettings.RetentionDaysOffered)})");
        });

        builder.HasKey(settings => settings.Id);

        builder.Property(settings => settings.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(settings => settings.RetentionDays);

        builder.Property(settings => settings.DriverBootId).HasColumnType("text");

        builder.Property(settings => settings.DriverSeq).HasDefaultValue(0L);

        builder.Ignore(settings => settings.DriverPosition);

        builder.Property(settings => settings.DriverEarlierBootId).HasColumnType("text");

        builder.Property(settings => settings.DriverEarlierSeq).HasDefaultValue(0L);

        builder.Ignore(settings => settings.DriverEarlierPosition);
    }
}
