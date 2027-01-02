namespace Carina.Infrastructure.Recordings;

public sealed record RecordingMoveSettings
{
    public static readonly RecordingMoveSettings Default = new(
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(1));

    public RecordingMoveSettings(
        TimeSpan beforeFirstTick,
        TimeSpan betweenTicks,
        TimeSpan clearOfAStart,
        TimeSpan restAfterBeingPutBack)
    {
        foreach (TimeSpan wait in (TimeSpan[])[beforeFirstTick, betweenTicks, clearOfAStart, restAfterBeingPutBack])
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(wait, TimeSpan.Zero);
        }

        BeforeFirstTick = beforeFirstTick;
        BetweenTicks = betweenTicks;
        ClearOfAStart = clearOfAStart;
        RestAfterBeingPutBack = restAfterBeingPutBack;
    }

    public TimeSpan BeforeFirstTick { get; }

    public TimeSpan BetweenTicks { get; }

    public TimeSpan ClearOfAStart { get; }

    public TimeSpan RestAfterBeingPutBack { get; }
}
