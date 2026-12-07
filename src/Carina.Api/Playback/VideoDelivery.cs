using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Domain.Playback;
using Carina.Domain.Recordings;
using Carina.Domain.Streaming;

namespace Carina.Api.Playback;

public static class VideoDelivery
{
    public const string Path = "/api/videos/{id}";

    public const string WithTheTicketInThePath = "/api/videos/{id}/with-ticket/{ticket}/{*name}";

    public const string Source = "source";

    public static readonly string[] Methods = [HttpMethods.Get, HttpMethods.Head];

    public static Task Invoke(HttpContext context, string id, PlaybackService playback)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(playback);

        context.Response.Headers.AcceptRanges = ByteRange.Unit;

        if (RecordingIdText.Read(id) is not { } recordingId)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;

            return Task.CompletedTask;
        }

        AskedSource source = AskedSource.Read(context.Request.Query[Source]);

        if (source.Answer is SourceAnswer.NotOneOfThese)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;

            return Task.CompletedTask;
        }

        if (context.User.Identity?.IsAuthenticated is true)
        {
            return ServeAsync(context, recordingId, source.Source, playback);
        }

        return context.RequestServices
            .GetRequiredService<PlaybackTicketGate>()
            .AdmitForAsLongAsTheGrantLastsAsync(
            context,
            PlaybackTicketService.TargetOf(recordingId),
            (_, _) => ServeAsync(context, recordingId, source.Source, playback));
    }

    private static async Task ServeAsync(
        HttpContext context,
        RecordingId recordingId,
        PlaybackSource from,
        PlaybackService playback)
    {
        ServiceResult<PlaybackOffer, PlaybackFailure> offered =
            await playback.OfferAsync(
                recordingId,
                SoundTrack.Main,
                from,
                PlaybackAudience.ExternalPlayer,
                context.RequestAborted);

        if (!offered.IsSuccess)
        {
            context.Response.StatusCode = PlaybackStatus.Of(offered.ErrorType);

            return;
        }

        PlaybackFile file = offered.Data!.Handover;
        ByteRange asked = ByteRange.Read(context.Request.Headers.Range, file.Bytes);

        if (asked.Answer is RangeAnswer.OutOfReach)
        {
            RangedFile.Refuse(context, file.Bytes);

            return;
        }

        if (HttpMethods.IsHead(context.Request.Method))
        {
            Describe(context, file, asked);

            return;
        }

        ServiceResult<Stream, PlaybackFailure> opened = playback.Open(file);

        if (!opened.IsSuccess)
        {
            context.Response.StatusCode = PlaybackStatus.Of(opened.ErrorType);

            return;
        }

        await using Stream reading = opened.Data!;

        Describe(context, file, asked);
        reading.Seek(asked.From, SeekOrigin.Begin);

        RangedFile.HandedOver handed =
            await RangedFile.HandOverAsync(reading, context.Response.Body, asked.Count, context.RequestAborted);

        if (handed.CutShort)
        {
            context.Abort();
        }

        if (handed.Unread is { } unread)
        {
            context.RequestServices.GetRequiredService<PlaybackRecord>().ReadingFailedPartWay(file, unread);
        }
    }

    private static void Describe(HttpContext context, PlaybackFile file, ByteRange asked)
        => RangedFile.Describe(context, PlaybackMediaType.Of(file.Name), asked, file.Bytes);
}
