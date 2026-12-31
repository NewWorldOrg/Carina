using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;

using Carina.BroadcastTestSupport;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;

using static Carina.Infrastructure.Tests.Unit.Infra.Streaming.LiveTranscoding;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

[SupportedOSPlatform("linux")]
[Trait("Category", "Material")]
public sealed class LiveFragmentMaterialTests : IDisposable
{
    private const double LongestPieceInSeconds = 0.1;

    private static readonly TimeSpan FurtherInThanASampleLasts = TimeSpan.FromHours(13);

    private readonly string room = Directory.CreateTempSubdirectory("carina-fragments").FullName;

    public void Dispose() => Directory.Delete(room, recursive: true);

    public static TheoryData<string> EveryProfile => LiveTranscoding.EveryProfile;

    [Theory(DisplayName = "BR-PD-006: every piece the live transcoder writes while the broadcast goes on carries the picture and the sound together, and the pieces come no further than a tenth of a second apart")]
    [MemberData(nameof(EveryProfile))]
    public async Task BrPd006EveryPieceTheLiveTranscoderWritesCarriesThePictureAndTheSoundTogether(string profile)
    {
        string written = await (SyntheticBroadcast.AsMeasured() with { Length = PastTheProbe })
            .WriteAsync(Path.Combine(room, "live.m2ts"));

        Fragments measured = Fragments.Of(await LiveAsync(written, LiveProfile.Find(profile)!));

        Assert.True(measured.Counted > 2, $"the transcoder wrote {measured.Counted} piece(s), so nothing was measured");
        Assert.True(
            measured.Both >= measured.Counted - 1 && measured.TheOnlyOneApartIsTheLast,
            $"of {measured.Counted} pieces {measured.Both} carried both, {measured.PictureAlone} the picture alone, "
            + $"{measured.SoundAlone} the sound alone and {measured.Neither} neither; the end of the input may flush "
            + "one track out alone as the last piece, and nothing else may");
        Assert.True(
            measured.SecondsApart <= LongestPieceInSeconds,
            $"the pieces came {measured.SecondsApart:F4} s apart on average");
    }

    [Fact(DisplayName = "BR-PD-006: a live start that joins the sound part way through a frame, whose leftover reads as the header of another, writes the picture and the sound together with the sound on the broadcast's clock")]
    public async Task BrPd006AStartPartWayThroughASoundFrameWritesTheSoundOnTheBroadcastsClock()
    {
        string written = await (SyntheticBroadcast.AsMeasured() with
        {
            Length = PastTheProbe,
            StartsAt = FurtherInThanASampleLasts,
            WithCaptions = false,
            WithSuperimpose = false,
        }).WriteAsync(Path.Combine(room, "whole.m2ts"));
        string joined = Path.Combine(room, "joined.m2ts");

        await File.WriteAllBytesAsync(joined, SoundJoinedPartWay.Into(await File.ReadAllBytesAsync(written), SyntheticBroadcast.PmtPid));

        Assert.True(
            await FirstSoundIsUntimedAsync(joined),
            "the first sound the decoder gives back from the joined stream carries a time, so the start this test is about never happens");

        Fragments measured = Fragments.Of(await LiveAsync(joined, LiveProfile.Hd30));

        Assert.True(measured.Both > 0, $"the transcoder wrote {measured.Counted} piece(s) and none carried both");
        Assert.True(measured.FirstPicture is not null && measured.FirstSound is not null, "the transcoder wrote no picture or no sound");

        long apart = (long)measured.FirstSound.Value - (long)measured.FirstPicture.Value;

        Assert.True(
            Math.Abs(apart) < LivePts.Hertz,
            string.Create(CultureInfo.InvariantCulture, $"the sound began {apart} ticks from the first picture"));
    }

    private static async Task<bool> FirstSoundIsUntimedAsync(string joined)
    {
        IReadOnlyList<string> live = FfmpegLiveInvocation.Arguments(Service, LiveProfile.Hd30, Interlaced, LiveEncoder.Software, Machine, CaptionOutlet.None);
        var start = new ProcessStartInfo(Ffprobe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        foreach (string argument in (string[])
                 [
                     "-hide_banner",
                     "-loglevel",
                     "error",
                     .. Following(live, "-probesize"),
                     .. Following(live, "-analyzeduration"),
                     "-select_streams",
                     string.Create(CultureInfo.InvariantCulture, $"p:{Service.Value}:a:0"),
                     "-show_entries",
                     "frame=pts",
                     "-of",
                     "csv=p=0",
                     "-i",
                     FfmpegLiveInvocation.Input,
                 ])
        {
            start.ArgumentList.Add(argument);
        }

        using Process probing = Process.Start(start)!;

        Task feeding = Task.Run(async () =>
        {
            await using (FileStream source = File.OpenRead(joined))
            {
                await source.CopyToAsync(probing.StandardInput.BaseStream);
            }

            probing.StandardInput.Close();
        });
        Task<string> complaint = probing.StandardError.ReadToEndAsync();
        string answer = await probing.StandardOutput.ReadToEndAsync();

        await feeding;
        await probing.WaitForExitAsync();

        Assert.True(probing.ExitCode is 0, await complaint);

        return answer.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() is "N/A";
    }

    private static string[] Following(IReadOnlyList<string> arguments, string option)
        => [option, arguments[arguments.ToList().IndexOf(option) + 1]];
}
