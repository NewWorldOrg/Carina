using Carina.Domain.Machines;
using Carina.Domain.Streaming;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Streaming;

public sealed class LiveEncoderSelection(
    LiveTranscodeSettings settings,
    IMachineCapabilityReader machine,
    ILogger<LiveEncoderSelection> logger)
    : ILiveEncoderSelector
{
    private static readonly IReadOnlyList<(VideoCodec Format, Faculty Needs)> OnTheCardAlone =
    [
        (VideoCodec.H265, Faculty.EncodeH265OnTheCard),
        (VideoCodec.Av1, Faculty.EncodeAv1OnTheCard),
    ];

    private string? fellBackOn;

    public async Task<LiveEncoderChoice> ChooseAsync(CancellationToken cancellationToken)
    {
        if (!LiveEncoders.OnTheCard(settings.Prefer))
        {
            return LiveEncoderChoice.Asked(settings.Prefer);
        }

        MachineCapabilities can = await machine.ReadAsync(cancellationToken);

        TellIfTheCardChanged(can);

        return can.CardIsUsable
            ? LiveEncoderChoice.Asked(settings.Prefer)
            : LiveEncoderChoice.FellBackToSoftware(can.Card, can.Note);
    }

    private void TellIfTheCardChanged(MachineCapabilities can)
    {
        string? standing = can.CardIsUsable ? null : $"{can.Card}: {can.Note}";
        string? before = Interlocked.Exchange(ref fellBackOn, standing);

        if (string.Equals(before, standing, StringComparison.Ordinal))
        {
            return;
        }

        if (standing is null)
        {
            logger.LogInformation(
                "The card can be encoded on again, so live viewing and playback are transcoded with {Encoder}",
                settings.Prefer);

            return;
        }

        logger.LogWarning(
            "The card cannot be encoded on ({Card}), so live viewing and playback are transcoded with the software encoder "
            + "instead of {Encoder}: {Note}",
            can.Card,
            settings.Prefer,
            can.Note);
    }

    public async Task<IReadOnlyList<VideoCodec>> FormatsAsync(CancellationToken cancellationToken)
    {
        if (!LiveEncoders.OnTheCard(settings.Prefer))
        {
            return [VideoCodecs.Unasked];
        }

        MachineCapabilities can = await machine.ReadAsync(cancellationToken);

        return
        [
            VideoCodecs.Unasked,
            .. OnTheCardAlone.Where(format => can.Has(format.Needs)).Select(format => format.Format),
        ];
    }
}
