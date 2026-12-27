using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Segments;

namespace Carina.Infrastructure.Segments;

public sealed record PicturesToRead(string Source, ServiceId Service, TimeSpan From, TimeSpan Until)
{
    public const int AtMost = 6;

    public static readonly TimeSpan Inside = TimeSpan.FromSeconds(0.3);

    public TimeSpan Between => (Until - From) / AtMost;

    public static PicturesToRead Of(string source, ProgrammeCopy programme, PlaceToSee place)
    {
        ArgumentNullException.ThrowIfNull(programme);
        ArgumentNullException.ThrowIfNull(place);

        return new PicturesToRead(source, programme.ServiceId, place.Starts + Inside, place.Ends - Inside);
    }
}

public sealed record SponsorLettersRead(bool? AreShown, string? Fault, Exception? Cause = null)
{
    public static SponsorLettersRead Read(bool areShown) => new(areShown, null);

    public static SponsorLettersRead Failed(string fault, Exception? cause = null) => new(null, fault, cause);
}

public interface ISponsorLettersReader
{
    Task<SponsorLettersRead> ReadAsync(PicturesToRead asked, CancellationToken cancellationToken);
}
