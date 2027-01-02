namespace Carina.Domain.Segments;

public sealed record HearingCounts(int Recordings, int Heard)
{
    public static readonly HearingCounts None = new(0, 0);
}

public interface IHearingCounter
{
    Task<HearingCounts> CountAsync(SpeechModel model, CancellationToken cancellationToken);
}
