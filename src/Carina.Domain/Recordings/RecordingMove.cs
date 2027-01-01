using Carina.Domain.Base;

using Puppis.Contracts;

namespace Carina.Domain.Recordings;

public sealed class RecordingMove
{
    public const int MaxReasonLength = 64;

    public const string HalfWrittenPrefix = ".carina-moving.";

    private const string ToldToStop = "stopAsked";

    private RecordingMove()
    {
    }

    public RecordingId RecordingId { get; private set; } = null!;

    public OutputRoot From { get; private set; } = null!;

    public OutputRoot To { get; private set; } = null!;

    public RecordingMoveStep Step { get; private set; }

    public string? Reason { get; private set; }

    public long? Bytes { get; private set; }

    public DateTime AskedAt { get; private set; }

    public DateTime ChangedAt { get; private set; }

    public bool IsUnderWay => Step is RecordingMoveStep.Waiting or RecordingMoveStep.Copying or RecordingMoveStep.Switched;

    public bool StopAsked => IsUnderWay && string.Equals(Reason, ToldToStop, StringComparison.Ordinal);

    public string? WhyItFailed => Step is RecordingMoveStep.Failed ? Reason : null;

    public IReadOnlyList<(OutputRoot Root, string Name)> FilesHeld
        => IsUnderWay
            ? [(From, FileOf(RecordingId)), (To, FileOf(RecordingId)), (To, HalfWrittenPrefix + FileOf(RecordingId))]
            : [];

    public static string FileOf(RecordingId recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        return RecordingFile.Of(recording.Wire);
    }

    public static RecordingMove Asked(RecordingId recording, OutputRoot from, OutputRoot to, long? bytes, DateTime at)
        => Rehydrate(recording, from, to, RecordingMoveStep.Waiting, null, bytes, at, at);

    public static RecordingMove Rehydrate(
        RecordingId recording,
        OutputRoot from,
        OutputRoot to,
        RecordingMoveStep step,
        string? reason,
        long? bytes,
        DateTime askedAt,
        DateTime changedAt)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        if (from.Equals(to))
        {
            throw new ArgumentException(
                $"A recording is moved from one disk to another, and '{to.Value}' is the disk it is already on.",
                nameof(to));
        }

        if (bytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytes), bytes, "A recording is never smaller than nothing.");
        }

        return new RecordingMove
        {
            RecordingId = recording,
            From = from,
            To = to,
            Step = step,
            Reason = Kept(step, reason),
            Bytes = bytes,
            AskedAt = UtcTimes.Required(askedAt, nameof(askedAt)),
            ChangedAt = UtcTimes.Required(changedAt, nameof(changedAt)),
        };
    }

    public RecordingMove Begun(DateTime at)
        => After(RecordingMoveStep.Waiting, "copied").At(RecordingMoveStep.Copying, null, at);

    public RecordingMove PutBack(DateTime at)
        => After(RecordingMoveStep.Copying, "put back to wait").At(RecordingMoveStep.Waiting, null, at);

    public RecordingMove InPlace(DateTime at)
        => After(RecordingMoveStep.Copying, "switched to the disk it was copied to").At(RecordingMoveStep.Switched, Reason, at);

    public RecordingMove Finished(DateTime at)
        => After(RecordingMoveStep.Switched, "finished").At(RecordingMoveStep.Done, null, at);

    public RecordingMove GivenUp(string reason, DateTime at)
        => IsUnderWay
            ? At(RecordingMoveStep.Failed, reason, at)
            : throw NotFromHere("given up");

    public RecordingMove ToBeStopped(DateTime at)
        => Step is RecordingMoveStep.Copying or RecordingMoveStep.Switched
            ? At(Step, ToldToStop, at)
            : throw NotFromHere("told to stop");

    private RecordingMove After(RecordingMoveStep before, string what)
        => Step == before ? this : throw NotFromHere(what);

    private InvalidOperationException NotFromHere(string what)
        => new(
            $"The move of recording {RecordingId.Wire} is at '{RecordingMoveSteps.Word(Step)}', and a move is not "
            + $"{what} from there.");

    private RecordingMove At(RecordingMoveStep step, string? reason, DateTime at)
        => Rehydrate(RecordingId, From, To, step, reason, Bytes, AskedAt, at);

    private static string? Kept(RecordingMoveStep step, string? reason)
    {
        if (reason is { Length: > MaxReasonLength })
        {
            throw new ArgumentException(
                $"Why a move failed is one word of the driver's, at most {MaxReasonLength} characters, but this has "
                + $"{reason.Length}.",
                nameof(reason));
        }

        bool stopping = string.Equals(reason, ToldToStop, StringComparison.Ordinal);

        bool fits = step switch
        {
            RecordingMoveStep.Failed => !string.IsNullOrWhiteSpace(reason) && !stopping,
            RecordingMoveStep.Copying or RecordingMoveStep.Switched => reason is null || stopping,
            _ => reason is null,
        };

        return fits
            ? reason
            : throw new ArgumentException(
                $"A move at '{RecordingMoveSteps.Word(step)}' does not carry '{reason}': only a failure says why, "
                + "and only a move being copied or switched is told to stop.",
                nameof(reason));
    }
}
