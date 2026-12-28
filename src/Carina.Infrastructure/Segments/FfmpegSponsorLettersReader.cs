using Carina.Domain.Base;
using Carina.Domain.Machines;
using Carina.Domain.Segments;
using Carina.Infrastructure.Machines;

namespace Carina.Infrastructure.Segments;

public sealed class FfmpegSponsorLettersReader(MachineSettings machine, SponsorLettersSettings settings, LowestPriorityScheduler lowest, TimeProvider clock) : ISponsorLettersReader
{
    public const string RoomPrefix = "carina-sponsors-";

    private const string Taken = "pictures.grey";

    private const int PictureLength = FfmpegPicturesInvocation.Width * FfmpegPicturesInvocation.Height;

    public async Task<SponsorLettersRead> ReadAsync(PicturesToRead asked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);

        string room = Directory.CreateTempSubdirectory(RoomPrefix).FullName;

        try
        {
            return await ReadInAsync(Path.Combine(room, Taken), asked, cancellationToken);
        }
        finally
        {
            Directory.Delete(room, recursive: true);
        }
    }

    private async Task<SponsorLettersRead> ReadInAsync(string pictures, PicturesToRead asked, CancellationToken cancellationToken)
    {
        ProgrammeSaid taken = await AnotherProgramme.SayAsync(
            machine.Programme,
            FfmpegPicturesInvocation.Arguments(asked, pictures),
            ProgrammePriority.Yielding,
            settings.LongestTaking,
            clock,
            cancellationToken);

        if (Fault(taken, pictures) is { } untaken)
        {
            return SponsorLettersRead.Failed(untaken);
        }

        byte[] lights = await File.ReadAllBytesAsync(pictures, cancellationToken);

        return lights.Length is 0 || lights.Length % PictureLength is not 0
            ? SponsorLettersRead.Failed($"ffmpeg wrote {lights.Length} bytes, which are no whole pictures: {taken.Complained}")
            : await ReadAsync([.. Enumerable.Range(0, lights.Length / PictureLength).Select(at => PictureAt(lights, at))], cancellationToken);
    }

    private async Task<SponsorLettersRead> ReadAsync(GreyPicture[] pictures, CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = new(settings.LongestReading, clock);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        CancellationToken reading = either.Token;

        try
        {
            return SponsorLettersRead.Read(await lowest.Run(() => SponsorLetters.AreShown(pictures, reading), reading));
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return SponsorLettersRead.Failed($"the letters were still being read after {settings.LongestReading}");
        }
    }

    private static GreyPicture PictureAt(byte[] lights, int at)
        => new(FfmpegPicturesInvocation.Width, FfmpegPicturesInvocation.Height, lights.AsMemory(at * PictureLength, PictureLength));

    private static string? Fault(ProgrammeSaid said, string written)
        => said switch
        {
            { Fault: not null } => $"ffmpeg did not run to its end: {said.Complained}",
            { ExitCode: not 0 } => $"ffmpeg exited {ProgrammeExit.Of(said.ExitCode)}: {said.Complained}",
            _ => File.Exists(written) ? null : $"ffmpeg wrote nothing: {said.Complained}",
        };
}
