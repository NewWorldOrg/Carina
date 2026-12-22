namespace Carina.Domain.Encodings;

public enum EncodeFallingBehindReason
{
    SlowerThanRealTime = 1,

    Backlog = 2,
}

public sealed record EncodeFallingBehind(EncodeFallingBehindReason Reason, double? BacklogHours);

public sealed record EncodeWaitingLength(EncodeJobId Job, TimeSpan Length, double? Done = null)
{
    public double SecondsLeft => Length.TotalSeconds * (1 - Math.Clamp(Done ?? 0, 0, 1));
}

public sealed record EncodeFinishedPace(EncodeJobId Job, TimeSpan Length, TimeSpan Took);

public sealed record EncodePace(IReadOnlyList<EncodeWaitingLength> Waiting, IReadOnlyList<EncodeFinishedPace> Finished)
{
    public static readonly EncodePace Unknown = new([], []);
}

public sealed record EncodeMeasuredSpeed(double SecondsPerMinute, int? Cores);

public static class EncodeFallingBehinds
{
    public const double RealTimeSecondsPerMinute = 60;

    public const int FewestFinished = 3;

    public static readonly TimeSpan LookedBack = TimeSpan.FromDays(7);

    public static readonly TimeSpan MostBacklog = TimeSpan.FromHours(24);

    public static DateTime FinishedSince(DateTime now) => now - LookedBack;

    public static EncodeMeasuredSpeed? Speed(EncodeQualityStanding quality)
    {
        ArgumentNullException.ThrowIfNull(quality);

        return quality.Settled is { Outcome: EncodeQualityOutcome.Measured, SecondsPerMinute: { } seconds } measured
            ? new EncodeMeasuredSpeed(seconds, measured.Cores)
            : null;
    }

    public static bool IsSlowerThanRealTime(EncodeMeasuredSpeed? measured, int coresARunTakes)
        => measured is { Cores: { } ranOn, SecondsPerMinute: > RealTimeSecondsPerMinute } && ranOn == coresARunTakes;

    public static EncodeFallingBehind? Of(EncodeMeasuredSpeed? measured, int coresARunTakes, EncodePace pace)
    {
        ArgumentNullException.ThrowIfNull(pace);

        if (IsSlowerThanRealTime(measured, coresARunTakes))
        {
            return new EncodeFallingBehind(EncodeFallingBehindReason.SlowerThanRealTime, null);
        }

        return Backlog(pace) is { } hours && hours > MostBacklog.TotalHours
            ? new EncodeFallingBehind(EncodeFallingBehindReason.Backlog, hours)
            : null;
    }

    public static double? Backlog(EncodePace pace)
    {
        ArgumentNullException.ThrowIfNull(pace);

        EncodeFinishedPace[] counted = [.. pace.Finished.Where(each => each.Length > TimeSpan.Zero && each.Took > TimeSpan.Zero)];

        if (counted.Length < FewestFinished)
        {
            return null;
        }

        double lengthPerSecond = counted.Sum(each => each.Length.TotalSeconds) / counted.Sum(each => each.Took.TotalSeconds);
        double secondsLeft = pace.Waiting.Where(each => each.Length > TimeSpan.Zero).Sum(each => each.SecondsLeft);

        return secondsLeft / lengthPerSecond / TimeSpan.FromHours(1).TotalSeconds;
    }
}
