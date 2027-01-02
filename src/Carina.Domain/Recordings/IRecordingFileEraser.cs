namespace Carina.Domain.Recordings;

public enum ErasureFault
{
    RootOutOfReach = 1,

    FileLeftBehind = 2,

    DriverUnreachable = 3,

    DriverRefused = 4,
}

public sealed record RecordingErasure
{
    private RecordingErasure(ErasureFault? fault, string? note, int filesRemoved, int? filesLeft, Exception? cause)
    {
        if (fault is { } named && !Enum.IsDefined(named))
        {
            throw new ArgumentOutOfRangeException(nameof(fault), fault, "An erasure fails in one of four ways.");
        }

        if (fault is null != note is null)
        {
            throw new ArgumentException(
                "An erasure that failed says why, and one that did not says nothing.",
                nameof(note));
        }

        if (filesRemoved < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(filesRemoved),
                filesRemoved,
                "An erasure removes what it removed, never less than none.");
        }

        if (filesLeft is not null && fault is not ErasureFault.FileLeftBehind)
        {
            throw new ArgumentException(
                $"Only an erasure that left a file behind counts what it left, and this one is {fault?.ToString() ?? "a success"}.",
                nameof(filesLeft));
        }

        if (filesLeft is < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(filesLeft),
                filesLeft,
                "An erasure that left files behind left at least one.");
        }

        Fault = fault;
        Note = note;
        FilesRemoved = filesRemoved;
        FilesLeft = filesLeft;
        Cause = cause;
    }

    public ErasureFault? Fault { get; }

    public string? Note { get; }

    public int FilesRemoved { get; }

    public int? FilesLeft { get; }

    public Exception? Cause { get; }

    public bool EverythingIsGone => Fault is null;

    public bool LeftFilesBehind => Fault is ErasureFault.FileLeftBehind;

    public static RecordingErasure Erased(int filesRemoved) => new(null, null, filesRemoved, null, null);

    public static RecordingErasure Refused(ErasureFault fault, string note, int? filesLeft = null, Exception? cause = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(note);

        return new RecordingErasure(fault, note, 0, filesLeft, cause);
    }
}

public interface IRecordingFileEraser
{
    Task<RecordingErasure> EraseAsync(
        RecordingId id,
        OutputRoot root,
        CancellationToken cancellationToken);

    Task<RecordingErasure> EraseWhereNoFileIsExpectedAsync(
        RecordingId id,
        OutputRoot root,
        CancellationToken cancellationToken);
}
