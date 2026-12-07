using Carina.Domain.Channels;
using Carina.Domain.Machines;
using Carina.Domain.Playback;
using Carina.Domain.Streaming;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Streaming;

public sealed class OnTheFlyPlayer(
    OnTheFlySettings settings,
    LiveTranscodeSettings transcoding,
    ITranscodeBudget budget,
    IPlaybackFileStore files,
    IStreamAttributeReader attributes,
    ILiveEncoderSelector selector,
    MachineSettings machine,
    TimeProvider clock,
    ILogger<OnTheFlyPlayer> logger) : IOnTheFlyPlayer
{
    public const int FirstChunk = 64 * 1024;

    public async Task<OnTheFlyStart> StartAsync(
        PlaybackFile file,
        ServiceId service,
        TimeSpan from,
        LiveProfile? profile,
        VideoCodec format,
        SoundPlacement sound,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(sound);
        ArgumentOutOfRangeException.ThrowIfLessThan(from, TimeSpan.Zero);

        if (WhatIsStillThere(file) is not { } source)
        {
            return OnTheFlyStart.Refused(
                OnTheFlyRefusal.NothingToPlay,
                "the recording holds no bytes to transcode.");
        }

        if (!(await selector.FormatsAsync(cancellationToken)).Contains(VideoCodecs.Named(format)))
        {
            return OnTheFlyStart.Refused(
                OnTheFlyRefusal.TranscoderWouldNotStart,
                LiveTranscoderFactory.NotEncodedHere(format));
        }

        TranscodeClaim claim = budget.Claim(TranscodePurpose.Playback);

        if (claim.Seat is not { } seat)
        {
            return OnTheFlyStart.Refused(OnTheFlyRefusal.TooManyAlready, claim.Refusal!.Said);
        }

        bool handedOver = false;

        try
        {
            OnTheFlyStart start = await StartedAsync(
                file,
                source,
                new OnTheFlyAsking(service, from, profile, format, sound),
                seat,
                cancellationToken);

            handedOver = start.Running;

            return start;
        }
        finally
        {
            if (!handedOver)
            {
                seat.Dispose();
            }
        }
    }

    public Task<CarriedSounds> SoundsAsync(
        PlaybackFile file,
        ServiceId service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(service);

        return WhatIsStillThere(file) is { } source
            ? attributes.SoundsAsync(source, service, cancellationToken)
            : Task.FromResult(CarriedSounds.Unread("the recording holds no bytes to read the sounds of."));
    }

    private async Task<OnTheFlyStart> StartedAsync(
        PlaybackFile file,
        StreamSource source,
        OnTheFlyAsking asked,
        ITranscodeSeat seat,
        CancellationToken cancellationToken)
    {
        StreamAttributeReading read = await attributes.ReadAsync(source, cancellationToken);

        if (!read.Measured)
        {
            logger.LogWarning(
                "The attributes of {File} under output root {Root} could not all be read "
                + "({Fault}, exit code {ExitCode}, assumed {FellBackOn}): {Note}; it is transcoded on assumed attributes",
                file.Name.Value,
                file.Root.Value,
                read.Fault,
                read.ExitCode,
                string.Join(", ", read.FellBackOn),
                read.Note);
        }

        LiveEncoderChoice chosen = await selector.ChooseAsync(cancellationToken);
        LiveProfile opening = asked.Profile ?? LiveProfile.Unasked(chosen.Encoder);

        long began = clock.GetTimestamp();

        LiveTranscoderStart started = TranscoderProcess.Start(
            transcoding,
            [
                .. FfmpegPlaybackInvocation.Arguments(
                    asked.Service,
                    opening,
                    read.Attributes,
                    chosen.Encoder,
                    machine,
                    source,
                    asked.From,
                    asked.Sound,
                    asked.Format),
                .. FfmpegLiveInvocation.DeliveryFromTheStart(),
            ],
            chosen,
            clock,
            cancellationToken);

        if (started.Transcoder is not { } transcoder)
        {
            return OnTheFlyStart.Refused(OnTheFlyRefusal.TranscoderWouldNotStart, started.Note);
        }

        return await WhatCameOutAsync(
            transcoder,
            new OnTheFlyBearing(began, asked.From, opening, read.Measured, seat),
            cancellationToken);
    }

    private async Task<OnTheFlyStart> WhatCameOutAsync(
        ILiveTranscoder transcoder,
        OnTheFlyBearing bearing,
        CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[FirstChunk];
        Task<int> mouthful = transcoder.Output.ReadAsync(buffer, cancellationToken).AsTask();
        int? first;

        try
        {
            first = await FirstMouthfulAsync(mouthful, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await AwayWithAsync(transcoder, mouthful);

            throw;
        }

        if (first is not { } read)
        {
            await AwayWithAsync(transcoder, mouthful);

            return OnTheFlyStart.Refused(
                OnTheFlyRefusal.TookTooLong,
                $"nothing had come out of the transcoder after {settings.LongestWaitForTheFirstByte}.");
        }

        if (read is 0)
        {
            TranscoderExit ended = await transcoder.Completion;

            await transcoder.DisposeAsync();

            return OnTheFlyStart.Refused(OnTheFlyRefusal.NothingCameOut, WhatItSaid(ended));
        }

        var standing = new OnTheFlyStanding(
            bearing.From,
            clock.GetElapsedTime(bearing.Began),
            bearing.Profile,
            transcoder.Encoder,
            bearing.Measured,
            bearing.Seat.Place,
            bearing.Seat.AtOnce);

        return OnTheFlyStart.Started(
            new OnTheFlyViewing(transcoder, standing, buffer.AsMemory(0, read), bearing.Seat.Dispose));
    }

    private async Task<int?> FirstMouthfulAsync(Task<int> mouthful, CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = new(settings.LongestWaitForTheFirstByte, clock);
        using CancellationTokenSource leash =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        try
        {
            return await mouthful.WaitAsync(leash.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return null;
        }
    }

    private static string WhatItSaid(TranscoderExit ended)
        => ended.Note.Length is 0
            ? "the transcoder ended without writing a picture."
            : ended.Note;

    private static async Task AwayWithAsync(ILiveTranscoder transcoder, Task<int> mouthful)
    {
        await transcoder.DisposeAsync();

        try
        {
            await mouthful;
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException or OperationCanceledException)
        {
            return;
        }
    }

    private StreamSource? WhatIsStillThere(PlaybackFile file)
        => files.Find(file.Root, file.Name).Found is { HoldsAnything: true } still ? files.SourceOf(still) : null;

    private readonly record struct OnTheFlyAsking(
        ServiceId Service,
        TimeSpan From,
        LiveProfile? Profile,
        VideoCodec Format,
        SoundPlacement Sound);

    private readonly record struct OnTheFlyBearing(
        long Began,
        TimeSpan From,
        LiveProfile Profile,
        bool Measured,
        ITranscodeSeat Seat);
}
