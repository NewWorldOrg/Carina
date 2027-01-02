using Carina.Domain.Segments;

namespace Carina.TestSupport;

public sealed class HeldSpeechModelStandings : ISpeechModelStandings
{
    public SpeechModelInUse? InUse { get; set; } = new(MadeUpSpeechModels.First, true);

    public IReadOnlyList<SpeechModelStanding> Standings { get; set; } = [];

    public SpeechModel? AskedWith { get; private set; }

    public IReadOnlyList<SpeechModelStanding> Read() => Standings;

    public SpeechModelStanding Of(SpeechModel model, SpeechModel chosenNow)
    {
        AskedWith = chosenNow;

        return Standings.Single(standing => standing.Model == model);
    }
}
