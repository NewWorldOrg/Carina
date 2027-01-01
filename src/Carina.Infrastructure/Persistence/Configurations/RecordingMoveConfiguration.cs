using Carina.Domain.Recordings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Carina.Infrastructure.Persistence.Configurations;

public sealed class RecordingMoveConfiguration : IEntityTypeConfiguration<RecordingMove>
{
    public const string TableName = "recording_move";

    public const string DisksCheck = "ck_recording_move_disks";

    public const string StepCheck = "ck_recording_move_step";

    public const int StepLength = 16;

    public void Configure(EntityTypeBuilder<RecordingMove> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint(DisksCheck, "to_disk <> from_disk");
            table.HasCheckConstraint(
                StepCheck,
                $"step IN ({string.Join(", ", RecordingMoveSteps.Words.Select(word => $"'{word}'"))})");
        });

        builder.HasKey(move => move.RecordingId);

        builder.Property(move => move.RecordingId)
            .HasConversion(id => id.Value, value => new RecordingId(value))
            .HasColumnName("recording_id")
            .ValueGeneratedNever();

        builder.Property(move => move.From)
            .HasConversion(disk => disk.Value, value => new OutputRoot(value))
            .HasColumnName("from_disk")
            .HasMaxLength(OutputRoot.MaxLength)
            .IsRequired();

        builder.Property(move => move.To)
            .HasConversion(disk => disk.Value, value => new OutputRoot(value))
            .HasColumnName("to_disk")
            .HasMaxLength(OutputRoot.MaxLength)
            .IsRequired();

        builder.Property(move => move.Step)
            .HasConversion(step => RecordingMoveSteps.Word(step), word => RecordingMoveSteps.Read(word))
            .HasColumnName("step")
            .HasMaxLength(StepLength)
            .IsRequired();

        builder.Property(move => move.Reason).HasColumnName("reason").HasMaxLength(RecordingMove.MaxReasonLength);

        builder.Property(move => move.Bytes).HasColumnName("bytes");

        builder.Property(move => move.AskedAt).HasColumnName("asked_at").IsRequired();

        builder.Property(move => move.ChangedAt).HasColumnName("changed_at").IsRequired();

        builder.HasOne<Recording>()
            .WithOne()
            .HasForeignKey<RecordingMove>(move => move.RecordingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
