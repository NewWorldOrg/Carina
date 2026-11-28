using Carina.Domain.Channels;
using Carina.Domain.Machines;
using Carina.Domain.Streaming;

namespace Carina.Infrastructure.Streaming;

public sealed class LiveTranscoderFactory(
    LiveTranscodeSettings settings,
    ITranscodeBudget budget,
    ILiveEncoderSelector selector,
    MachineSettings machine,
    TimeProvider clock) : ILiveTranscoderFactory
{
    public async Task<LiveTranscoderStart> StartAsync(
        ServiceId service,
        LiveProfile profile,
        VideoCodec format,
        SoundPlacement sound,
        StreamAttributes attributes,
        CaptionOutlet captions,
        LiveProbe probe,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(attributes);

        if (!(await selector.FormatsAsync(cancellationToken)).Contains(VideoCodecs.Named(format)))
        {
            return LiveTranscoderStart.Failed(TranscoderFault.Refused, NotEncodedHere(format));
        }

        TranscodeClaim claim = budget.Claim(TranscodePurpose.Live);

        if (claim.Seat is not { } seat)
        {
            return LiveTranscoderStart.Refused(claim.Refusal!);
        }

        bool handedOver = false;

        try
        {
            LiveTranscoderStart started =
                await StartedAsync(service, profile, format, sound, attributes, captions, probe, seat, cancellationToken);

            handedOver = started.Running;

            return started;
        }
        finally
        {
            if (!handedOver)
            {
                seat.Dispose();
            }
        }
    }

    public static string NotEncodedHere(VideoCodec format)
        => $"this machine does not encode a picture in {VideoCodecs.NameOf(format)}.";

    private async Task<LiveTranscoderStart> StartedAsync(
        ServiceId service,
        LiveProfile profile,
        VideoCodec format,
        SoundPlacement sound,
        StreamAttributes attributes,
        CaptionOutlet captions,
        LiveProbe probe,
        ITranscodeSeat seat,
        CancellationToken cancellationToken)
    {
        LiveEncoderChoice chosen = await selector.ChooseAsync(cancellationToken);
        IReadOnlyList<string> invocation =
        [
            .. FfmpegLiveInvocation.Arguments(service, profile, attributes, chosen.Encoder, machine, captions, sound, format, probe),
            .. FfmpegLiveInvocation.Delivery(),
        ];
        CaptionPipe? drawn = captions is CaptionOutlet.Drawn ? new CaptionPipe(new CaptionCanvas(attributes.Size)) : null;
        TranscoderPipe still = new();
        LiveTranscoderStart started;

        try
        {
            started = TranscoderProcess.Start(
                settings,
                [
                    .. invocation,
                    .. FfmpegLiveInvocation.StillDelivery(service, profile, attributes, still.Descriptor),
                    .. drawn is null ? [] : FfmpegLiveInvocation.CaptionDelivery(service, drawn.Descriptor),
                ],
                chosen,
                clock,
                cancellationToken,
                drawn,
                still);
        }
        catch (Exception)
        {
            drawn?.Dispose();
            still.Dispose();

            throw;
        }

        return started.Transcoder is { } transcoder
            ? LiveTranscoderStart.Started(new SeatedTranscoder(transcoder, seat))
            : started;
    }
}
