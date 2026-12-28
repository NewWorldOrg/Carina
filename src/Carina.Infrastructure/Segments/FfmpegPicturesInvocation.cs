using System.Globalization;

using Carina.Domain.Channels;

namespace Carina.Infrastructure.Segments;

public static class FfmpegPicturesInvocation
{
    public const int Width = 1920;

    public const int Height = 1080;

    public static IReadOnlyList<string> Arguments(PicturesToRead asked, string destination)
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
            "-filter_threads",
            "1",
            "-fflags",
            "discardcorrupt",
            "-skip_frame",
            "nokey",
            "-copyts",
            "-ss",
            Seconds(asked.From),
            "-t",
            Seconds(asked.Until - asked.From),
            "-i",
            asked.Source,
            "-map",
            Selecting(asked.Service),
            "-vf",
            string.Create(CultureInfo.InvariantCulture, $"select=isnan(prev_selected_t)+gte(t-prev_selected_t\\,{Seconds(asked.Between)}),scale={Width}:{Height},format=gray"),
            "-frames:v",
            PicturesToRead.AtMost.ToString(CultureInfo.InvariantCulture),
            "-fps_mode",
            "passthrough",
            "-c:v",
            "rawvideo",
            "-f",
            "rawvideo",
            destination,
        ];
    }

    private static string Selecting(ServiceId service)
    {
        int programNumber = service.Value;

        return string.Create(CultureInfo.InvariantCulture, $"0:p:{programNumber}:v:0");
    }

    private static string Seconds(TimeSpan length) => length.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
}
