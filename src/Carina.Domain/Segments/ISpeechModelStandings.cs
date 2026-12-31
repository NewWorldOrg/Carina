namespace Carina.Domain.Segments;

public interface ISpeechModelStandings
{
    SpeechModelInUse? InUse { get; }

    IReadOnlyList<SpeechModelStanding> Read();
}
