using System.Diagnostics;

using Carina.BroadcastTestSupport;
using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Machines;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

internal static class LiveTranscoding
{
    public const string Ffprobe = "ffprobe";

    public static readonly TimeSpan PastTheProbe = TimeSpan.FromSeconds(12);

    public static readonly ServiceId Service = new(SyntheticBroadcast.SomeProgramNumber);

    public static readonly MachineSettings Machine = new();

    public static readonly StreamAttributes Interlaced = new(
        new VideoSize(1440, 1080),
        ScanType.Interlaced,
        FrameRate.BroadcastFrames,
        AudioMode.Stereo);

    public static TheoryData<string> EveryProfile => [.. LiveProfile.All.Select(profile => profile.Name)];

    public static async Task<byte[]> LiveAsync(string written, LiveProfile profile)
    {
        var start = new ProcessStartInfo(FfmpegProgramme.Default)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        foreach (string argument in (string[])
                 [
                     .. FfmpegLiveInvocation.Arguments(Service, profile, Interlaced, LiveEncoder.Software, Machine, CaptionOutlet.None),
                     .. FfmpegLiveInvocation.Delivery(),
                 ])
        {
            start.ArgumentList.Add(argument);
        }

        using Process running = Process.Start(start)!;

        Task feeding = Task.Run(async () =>
        {
            await using (FileStream source = File.OpenRead(written))
            {
                await source.CopyToAsync(running.StandardInput.BaseStream);
            }

            running.StandardInput.Close();
        });
        Task<string> complaint = running.StandardError.ReadToEndAsync();

        using MemoryStream delivered = new();

        await running.StandardOutput.BaseStream.CopyToAsync(delivered);
        await running.WaitForExitAsync();

        Assert.True(running.ExitCode is 0, await complaint);

        await feeding;

        return delivered.ToArray();
    }
}
