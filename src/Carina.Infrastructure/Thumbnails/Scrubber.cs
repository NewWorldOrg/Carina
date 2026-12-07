using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Thumbnails;
using Carina.Infrastructure.Encodings;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Thumbnails;

public sealed class Scrubber(
    IRecordingDirectory recordings,
    IThumbnailRenderer renderer,
    IntegritySettings mounts,
    TroublesToldLately lately,
    ILogger<Scrubber> logger) : IScrubFrames
{
    private const string NoFrame = "scrub:no-frame";

    public async Task<ScrubFrame> AtAsync(RecordingId id, TimeSpan at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (at < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(at),
                at,
                "A picture is taken out of a recording, not before it.");
        }

        if (await recordings.FindAsync(id, cancellationToken) is not { } recording)
        {
            return ScrubFrame.Refused(ScrubRefusal.NoSuchRecording);
        }

        if (recording.IsInFlight)
        {
            return ScrubFrame.Refused(ScrubRefusal.StillBeingWritten);
        }

        if (Mounted(recording.OutputRoot) is not { } root)
        {
            return ScrubFrame.Refused(ScrubRefusal.SourceOutOfReach);
        }

        ThumbnailRender drawn = await renderer.FrameAsync(
            new ThumbnailFrameRequest(
                Path.Combine(root, recording.FileName.Value),
                recording.ServiceId,
                RecordingSeam.KeepClear(at, RecordingGap.SeamsIn(recording.StartedAtActual, recording.Gaps))),
            cancellationToken);

        if (drawn.Picture is { } picture)
        {
            lately.Cleared(NoFrame, id.Value);

            return ScrubFrame.Of(picture);
        }

        if (drawn.Fault is ThumbnailFault.SourceOutOfReach)
        {
            return ScrubFrame.Refused(ScrubRefusal.SourceOutOfReach);
        }

        logger.Log(
            lately.IsNews(NoFrame, id.Value) ? LogLevel.Warning : LogLevel.Debug,
            "Recording {Recording} gave no frame at {At}: {Fault} ({ExitCode}). {Note}",
            id.Wire,
            at,
            drawn.Fault,
            drawn.ExitCode,
            drawn.Note);

        return ScrubFrame.Refused(ScrubRefusal.NothingWasDrawn);
    }

    private string? Mounted(OutputRoot root)
        => mounts.OutputRoots.FirstOrDefault(candidate => candidate.Root.Equals(root))?.Path;
}
