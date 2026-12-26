using System.Globalization;

using Carina.Domain.Channels;

namespace Carina.Infrastructure.Segments;

public static class FfmpegWordsInvocation
{
    public const int SampleRate = 16_000;

    private const string Whole = "asetpts=PTS-STARTPTS,aresample=16000:async=1:first_pts=0";

    private const string MainSoundOnly = "pan=mono|c0=c0,asetpts=PTS-STARTPTS,aresample=16000:async=1:first_pts=0";

    public static IReadOnlyList<string> Arguments(WordsToHear asked, string destination)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentException.ThrowIfNullOrEmpty(destination);

        return
        [
            "-nostdin",
            "-hide_banner",
            "-loglevel",
            "error",
            "-y",
            "-threads",
            "1",
            "-fflags",
            "discardcorrupt",
            "-copyts",
            "-ss",
            Seconds(asked.From),
            "-t",
            Seconds(asked.Until - asked.From),
            "-i",
            asked.Source,
            "-map",
            Selecting(asked.Service),
            "-af",
            asked.CarriesTwoSounds ? MainSoundOnly : Whole,
            "-ac",
            "1",
            "-c:a",
            "pcm_s16le",
            "-f",
            "wav",
            destination,
        ];
    }

    private static string Selecting(ServiceId service)
    {
        int programNumber = service.Value;

        return string.Create(CultureInfo.InvariantCulture, $"0:p:{programNumber}:a:0");
    }

    private static string Seconds(TimeSpan length) => length.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
}
