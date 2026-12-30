using System.Globalization;

using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Infrastructure.Streaming;

namespace Carina.Infrastructure.Encodings;

public static class FfmpegQualityInvocation
{
    public const string Trimmed = "mpegts";

    public const string Made = "mp4";

    public const int Revision = 1;

    public const string SamePace = "settb=1/60,setpts=N";

    public const int FramesAnAlignmentLooksAt = 240;

    public static readonly TimeSpan SampleLength = TimeSpan.FromSeconds(60);

    public static readonly IReadOnlyList<TimeSpan> SampleStarts = [TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(600)];

    public static readonly TimeSpan ShortestSource = TimeSpan.FromMinutes(11);

    public static IReadOnlyList<string> Version() => ["-hide_banner", "-version"];

    public static IReadOnlyList<string> Cut(string source, ServiceId service, TimeSpan from, string sample)
    {
        ArgumentException.ThrowIfNullOrEmpty(source);
        ArgumentException.ThrowIfNullOrEmpty(sample);
        ArgumentOutOfRangeException.ThrowIfLessThan(from, TimeSpan.Zero);

        return
        [
            .. Quietly("error"),
            "-y",
            .. FfmpegEncodeInvocation.Probing(),
            .. FfprobeInvocation.LeavingOutWhatArrivedBroken(true),
            "-ss",
            Seconds(from),
            "-t",
            Seconds(SampleLength),
            "-i",
            source,
            "-map",
            FfmpegEncodeInvocation.VideoStream(service),
            "-c",
            "copy",
            "-f",
            Trimmed,
            sample,
        ];
    }

    public static IReadOnlyList<string> Trial(
        string sample,
        EncodeProfile profile,
        EncodeEncoder encoder,
        MachineSettings machine,
        int cores,
        string made)
    {
        ArgumentException.ThrowIfNullOrEmpty(sample);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentException.ThrowIfNullOrEmpty(machine.RenderNode);
        ArgumentException.ThrowIfNullOrEmpty(made);
        ArgumentOutOfRangeException.ThrowIfLessThan(cores, 1);

        string threads = cores.ToString(CultureInfo.InvariantCulture);

        return
        [
            .. Quietly("error"),
            "-y",
            "-filter_threads",
            threads,
            .. FfmpegEncodeInvocation.Device(encoder, machine.RenderNode),
            "-threads",
            threads,
            "-i",
            sample,
            "-map",
            "0:v:0",
            .. FfmpegEncodeInvocation.Filtering(profile, encoder),
            .. FfmpegEncodeInvocation.Encoding(profile, encoder, EncodeRate.Of(profile)),
            "-threads",
            threads,
            "-an",
            "-f",
            Made,
            made,
        ];
    }

    public static IReadOnlyList<string> Compared(string made, string sample, EncodeProfile profile, int lead, int cores, int? frames)
    {
        ArgumentException.ThrowIfNullOrEmpty(made);
        ArgumentException.ThrowIfNullOrEmpty(sample);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentOutOfRangeException.ThrowIfNegative(lead);
        ArgumentOutOfRangeException.ThrowIfLessThan(cores, 1);

        if (frames is { } few)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(few, 1);
        }

        string threads = cores.ToString(CultureInfo.InvariantCulture);

        return
        [
            .. Quietly("info"),
            "-filter_complex_threads",
            threads,
            "-threads",
            threads,
            "-i",
            made,
            "-threads",
            threads,
            "-i",
            sample,
            "-lavfi",
            Graph(profile, lead),
            .. Looking(frames),
            "-f",
            "null",
            "-",
        ];
    }

    public static string Graph(EncodeProfile profile, int lead)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentOutOfRangeException.ThrowIfNegative(lead);

        string shaped = FfmpegEncodeInvocation.Filter(profile, EncodeEncoder.Software);
        string source = string.Join(
            ',',
            new[] { shaped, string.Create(CultureInfo.InvariantCulture, $"trim=start_frame={lead}"), SamePace }.Where(step => step.Length > 0));

        return $"[1:v]{source}[source];[0:v]{SamePace}[made];[made][source]psnr=shortest=1";
    }

    private static IReadOnlyList<string> Looking(int? frames)
        => frames is { } few ? ["-frames:v", few.ToString(CultureInfo.InvariantCulture)] : [];

    private static IReadOnlyList<string> Quietly(string level) => ["-nostdin", "-hide_banner", "-loglevel", level, "-nostats"];

    private static string Seconds(TimeSpan span) => span.TotalSeconds.ToString(FfmpegEncodeInvocation.Seconds, CultureInfo.InvariantCulture);
}
