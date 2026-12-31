using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Segments;

namespace Carina.Infrastructure.Segments;

public sealed record WordsToHear(string Source, ServiceId Service, TimeSpan From, TimeSpan Until, bool CarriesTwoSounds)
{
    public static readonly TimeSpan Around = TimeSpan.FromSeconds(0.3);

    public static WordsToHear Of(string source, ProgrammeCopy programme, PlaceToHear place)
    {
        ArgumentNullException.ThrowIfNull(programme);
        ArgumentNullException.ThrowIfNull(place);

        TimeSpan from = place.Starts - Around;

        return new WordsToHear(source, programme.ServiceId, from < TimeSpan.Zero ? TimeSpan.Zero : from, place.Ends + Around, programme.Audio is AudioMode.DualMono);
    }
}

public sealed record WordsListened(string? Text, string? Fault, Exception? Cause = null)
{
    public static WordsListened Heard(string text) => new(text, null);

    public static WordsListened Failed(string fault, Exception? cause = null) => new(null, fault, cause);
}

public interface IWordsListener
{
    bool IsReady { get; }

    Task<WordsListened> ListenAsync(SpeechModel model, WordsToHear asked, CancellationToken cancellationToken);
}
