namespace Carina.Domain.Encodings;

public enum EncodeFallingBehindReason
{
    SlowerThanRealTime = 1,

    Backlog = 2,
}

public sealed record EncodeFallingBehind(EncodeFallingBehindReason Reason, double? BacklogHours);

public sealed record EncodeWaitingLength(EncodeJobId Job, TimeSpan Length);

public sealed record EncodeFinishedPace(EncodeJobId Job, TimeSpan Length, TimeSpan Took);

public sealed record EncodePace(IReadOnlyList<EncodeWaitingLength> Waiting, IReadOnlyList<EncodeFinishedPace> Finished)
{
    public static readonly EncodePace Unknown = new([], []);
}

public static class EncodeFallingBehinds
{
    public const double RealTimeSecondsPerMinute = 60;

    public const int FewestFinished = 3;

    public static readonly TimeSpan LookedBack = TimeSpan.FromDays(7);

    public static readonly TimeSpan MostBacklog = TimeSpan.FromHours(24);

    public static DateTime FinishedSince(DateTime now) => now - LookedBack;

    public static double? SecondsPerMinute(EncodeQualityStanding quality)
    {
        ArgumentNullException.ThrowIfNull(quality);

        return quality.Settled is { Outcome: EncodeQualityOutcome.Measured } measured ? measured.SecondsPerMinute : null;
    }

    public static EncodeFallingBehind? Of(double? secondsPerMinute, EncodePace pace)
    {
        ArgumentNullException.ThrowIfNull(pace);

        if (secondsPerMinute is > RealTimeSecondsPerMinute)
        {
            return new EncodeFallingBehind(EncodeFallingBehindReason.SlowerThanRealTime, null);
        }

        return Backlog(pace) is { } hours && TimeSpan.FromHours(hours) > MostBacklog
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
        double waitingSeconds = pace.Waiting.Where(each => each.Length > TimeSpan.Zero).Sum(each => each.Length.TotalSeconds);

        return waitingSeconds / lengthPerSecond / TimeSpan.FromHours(1).TotalSeconds;
    }
}
