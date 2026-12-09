namespace Carina.Domain.Logs;

public sealed class LogSettings
{
    public const int TheOnlyRow = 1;

    public static readonly IReadOnlyList<int> RetentionDaysOffered = [7, 30, 90, 180, 365];

    private LogSettings()
    {
    }

    public int Id { get; private set; }

    public int? RetentionDays { get; private set; }

    public string? DriverBootId { get; private set; }

    public long DriverSeq { get; private set; }

    public DriverLogPosition DriverPosition => new(DriverBootId, DriverSeq);

    public string? DriverEarlierBootId { get; private set; }

    public long DriverEarlierSeq { get; private set; }

    public DriverLogPosition DriverEarlierPosition => new(DriverEarlierBootId, DriverEarlierSeq);

    public static LogSettings Rehydrate(
        int id,
        int? retentionDays,
        string? driverBootId,
        long driverSeq,
        string? driverEarlierBootId,
        long driverEarlierSeq)
    {
        if (id != TheOnlyRow)
        {
            throw new ArgumentOutOfRangeException(nameof(id), id, "The log settings are one row.");
        }

        if (!Offers(retentionDays))
        {
            throw new ArgumentOutOfRangeException(
                nameof(retentionDays),
                retentionDays,
                $"Lines are kept for {string.Join(", ", RetentionDaysOffered)} days, or without an end.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(driverSeq);
        ArgumentOutOfRangeException.ThrowIfNegative(driverEarlierSeq);

        return new LogSettings
        {
            Id = id,
            RetentionDays = retentionDays,
            DriverBootId = driverBootId,
            DriverSeq = driverSeq,
            DriverEarlierBootId = driverEarlierBootId,
            DriverEarlierSeq = driverEarlierSeq,
        };
    }

    public static bool Offers(int? days) => days is not { } kept || RetentionDaysOffered.Contains(kept);

    public static LogSettings Set(int? retentionDays) => Rehydrate(TheOnlyRow, retentionDays, null, 0, null, 0);

    public static DriverLogPosition DriverPositionOver(LogSettings? held) => held?.DriverPosition ?? DriverLogPosition.Start;

    public static DriverLogPosition DriverEarlierPositionOver(LogSettings? held)
        => held?.DriverEarlierPosition ?? DriverLogPosition.Start;

    public static int? RetentionDaysOver(LogSettings? held) => held?.RetentionDays;

    public DateTime? ForgetsBefore(DateTime now) => RetentionDays is { } days ? now.AddDays(-days) : null;

    public bool KeepsLessThan(LogSettings? before)
        => RetentionDays is { } days && (RetentionDaysOver(before) is not { } was || days < was);
}
