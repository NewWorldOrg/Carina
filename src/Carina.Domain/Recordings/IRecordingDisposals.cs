namespace Carina.Domain.Recordings;

public interface IRecordingDisposals
{
    bool IsUnderWay(RecordingId recording);

    IDisposable? Begin(RecordingId recording);
}
