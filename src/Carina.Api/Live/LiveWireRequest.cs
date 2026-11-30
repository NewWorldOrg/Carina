using System.Globalization;

using Carina.Domain.Channels;
using Carina.Domain.Streaming;

using Microsoft.Extensions.Primitives;

namespace Carina.Api.Live;

public static class LiveWireRequest
{
    public const string Network = "network";

    public const string Service = "service";

    public const string Profile = "profile";

    public const string Sound = "sound";

    public const string Format = "format";

    public const string Wire = "wireId";

    public const string Replaces = "replacesWireId";

    public static readonly string TheKeyThereIs =
        $"A wire is asked for by `{Network}` and `{Service}` as whole numbers and `{Profile}` as one of "
        + $"{string.Join(", ", LiveProfile.All.Select(profile => profile.Name))}, each said once. "
        + $"`{Sound}` is left out for the main sound, or said once as one of "
        + $"{string.Join(", ", SoundTracks.Names)}. "
        + $"`{Format}` is left out for {VideoCodecs.H264IsCalled}, or said once as one of "
        + $"{string.Join(", ", VideoCodecs.Names)}.";

    public static LiveSessionKey? KeyOf(IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!Numbered(query[Network], NetworkId.MinValue, NetworkId.MaxValue, out int network)
            || !Numbered(query[Service], ServiceId.MinValue, ServiceId.MaxValue, out int service)
            || query[Profile] is not { Count: 1 } named
            || LiveProfile.Find(named[0]) is not { } profile
            || Carried(query[Sound]) is not { } sound
            || Encoded(query[Format]) is not { } format)
        {
            return null;
        }

        return new LiveSessionKey(new NetworkId(network), new ServiceId(service), profile, sound, format);
    }

    public static LiveWireId? WireOf(IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);

        return Named(query[Wire]);
    }

    public static LiveWireId? ReplacedOf(IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);

        LiveWireId? replaced = Named(query[Replaces]);

        return replaced is not null && replaced.Equals(WireOf(query)) ? null : replaced;
    }

    private static LiveWireId? Named(StringValues said)
        => said.Count is 1 ? LiveWireId.Read(said[0]) : null;

    private static VideoCodec? Encoded(StringValues said)
        => said.Count switch
        {
            0 => VideoCodecs.Unasked,
            1 => VideoCodecs.Find(said[0]),
            _ => null,
        };

    private static SoundTrack? Carried(StringValues said)
        => said.Count switch
        {
            0 => SoundTrack.Main,
            1 => SoundTracks.Find(said[0]),
            _ => null,
        };

    private static bool Numbered(StringValues said, int lowest, int highest, out int number)
    {
        number = 0;

        return said.Count is 1
               && int.TryParse(said[0], NumberStyles.None, CultureInfo.InvariantCulture, out number)
               && number >= lowest
               && number <= highest;
    }
}
