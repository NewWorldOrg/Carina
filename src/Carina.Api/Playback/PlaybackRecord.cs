using Carina.Domain.Playback;
using Carina.Domain.Recordings;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;

namespace Carina.Api.Playback;

public enum OnTheFlyEnding
{
    Whole = 1,

    ViewerLeft = 2,

    CalledOff = 3,
}

public sealed class PlaybackRecord(TimeProvider clock, ILogger<PlaybackRecord> logger)
{
    public void TurnedAway(RecordingId recording, OnTheFlyRefusal refusal, string? note)
    {
        ArgumentNullException.ThrowIfNull(recording);

        LogLevel level = refusal is OnTheFlyRefusal.TooManyAlready or OnTheFlyRefusal.NothingToPlay
            ? LogLevel.Information
            : LogLevel.Warning;

        logger.Log(
            level,
            "Recording {Recording} could not be played by transcoding ({Refusal}): {Note}",
            recording.Wire,
            refusal,
            KeptErrorLines.OnOneLine(note));
    }

    public Playing Began(RecordingId recording, OnTheFlyStanding standing)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(standing);

        logger.LogInformation(
            "Recording {Recording} is played by transcoding from {FromSeconds} second(s) with {Encoder} in {Profile}",
            recording.Wire,
            Math.Round(standing.StartsAt.TotalSeconds, 1),
            standing.Encoder.Encoder,
            standing.Profile.Name);

        return new Playing(recording, clock.GetTimestamp());
    }

    public void Ended(Playing playing, Task<TranscoderExit> completion, bool viewerLeft)
    {
        ArgumentNullException.ThrowIfNull(completion);

        TranscoderExit? exit = completion.IsCompletedSuccessfully ? completion.Result : null;
        double seconds = Math.Round(clock.GetElapsedTime(playing.Since).TotalSeconds, 1);

        if (!viewerLeft && exit is { Fault: TranscoderFault.Refused })
        {
            logger.LogWarning(
                "Transcoding recording {Recording} for playback stopped part way with exit code {ExitCode} "
                + "after {Seconds} second(s): {KeptErrorLines}",
                playing.Recording.Wire,
                exit.ExitCode,
                seconds,
                KeptErrorLines.OnOneLine(exit.Note));

            return;
        }

        logger.LogInformation(
            "Playing recording {Recording} by transcoding ended as {Ending} after {Seconds} second(s)",
            playing.Recording.Wire,
            EndingOf(exit, viewerLeft),
            seconds);
    }

    public void SoundsUnread(RecordingId recording, CarriedSounds unread)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(unread);

        logger.LogWarning(
            "The sounds recording {Recording} carries could not be read: {Note}",
            recording.Wire,
            unread.Note);
    }

    public void ReadingFailedPartWay(PlaybackFile file, IOException failure)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(failure);

        logger.LogWarning(
            failure,
            "Reading {File} under output root {Root} failed part way through playback",
            file.Name.Value,
            file.Root.Value);
    }

    private static OnTheFlyEnding EndingOf(TranscoderExit? exit, bool viewerLeft)
    {
        if (viewerLeft)
        {
            return OnTheFlyEnding.ViewerLeft;
        }

        return exit is { RanToTheEnd: true } ? OnTheFlyEnding.Whole : OnTheFlyEnding.CalledOff;
    }

    public readonly record struct Playing(RecordingId Recording, long Since);
}
