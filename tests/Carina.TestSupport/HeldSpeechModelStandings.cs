using Carina.Domain.Segments;

namespace Carina.TestSupport;

public sealed class HeldSpeechModelStandings : ISpeechModelStandings
{
    public SpeechModelInUse? InUse { get; set; } = new(MadeUpSpeechModels.First, true);

    public IReadOnlyList<SpeechModelStanding> Standings { get; set; } = [];

    public IReadOnlyList<SpeechModelStanding> Read() => Standings;
}
