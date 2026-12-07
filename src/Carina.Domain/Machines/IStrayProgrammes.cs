namespace Carina.Domain.Machines;

public enum StrayFate
{
    Stopped = 1,

    AlreadyGone = 2,

    AnotherProgrammeHasThatId = 3,

    CouldNotBeStopped = 4,
}

public sealed record StrayStop(StrayFate Fate, string Why, Exception? Cause)
{
    public static StrayStop Of(StrayFate fate)
    {
        if (fate is StrayFate.CouldNotBeStopped)
        {
            throw new ArgumentOutOfRangeException(nameof(fate), fate, "A programme that could not be stopped says why.");
        }

        return new StrayStop(fate, string.Empty, null);
    }

    public static StrayStop Refused(Exception cause)
    {
        ArgumentNullException.ThrowIfNull(cause);

        return new StrayStop(StrayFate.CouldNotBeStopped, "the signal that stops it was refused", cause);
    }

    public static StrayStop Outlasted(TimeSpan patience)
        => new(
            StrayFate.CouldNotBeStopped,
            $"it was told to stop and was still there {patience.TotalSeconds:0.###} s later",
            null);
}

public interface IStrayProgrammes
{
    StrayStop Stop(RunningProgramme written);
}
