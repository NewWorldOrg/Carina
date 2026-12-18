using Carina.Api.Services;
using Carina.Domain.Base;
using Carina.Domain.Encodings;

namespace Carina.Api.Responder.Encoding;

public sealed record EncodeRouteResponder(EncodeEncoder Asked, EncodeEncoder Ran, EncodeSwerve? Swerved);

public sealed record EncodeHeadwayResponder(double? Portion, int? LeftSeconds, DateTime At);

public sealed record EncodeFailureResponder(EncodeFailure Failure, string Note, DateTime NoticedAt);

public sealed record EncodeTimelineResponder(
    double SourceStartSeconds,
    double HeadSkipSeconds,
    double CaptionShiftSeconds,
    double? SourceLengthSeconds,
    double? ArtefactLengthSeconds,
    double? DriftSeconds,
    bool? LengthsAgree)
{
    public const int Places = 6;

    public static EncodeTimelineResponder Of(EncodeTimeline timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        return new EncodeTimelineResponder(
            Seconds(timeline.SourceStart),
            Seconds(timeline.HeadSkip),
            Seconds(timeline.CaptionShift),
            Seconds(timeline.SourceLength),
            Seconds(timeline.ArtefactLength),
            Seconds(timeline.Drift),
            timeline.LengthsAgree);
    }

    private static double Seconds(TimeSpan span) => Math.Round(span.TotalSeconds, Places);

    private static double? Seconds(TimeSpan? span) => span is { } some ? Seconds(some) : null;
}

public sealed record EncodeJobResponder(
    Guid Id,
    string RecordingId,
    Guid ProfileId,
    Guid DestinationId,
    string OutputRoot,
    EncodeJobStatus Status,
    int Attempt,
    DateTime QueuedAt,
    DateTime? StartedAt,
    DateTime? EndedAt,
    EncodeCodec? Codec,
    EncodeEncoder? Encoder,
    EncodeRouteResponder? Route,
    EncodeHeadwayResponder? Headway,
    int? QuietForSeconds,
    bool Stalled,
    bool WaitingForAViewer,
    EncodeFailureResponder? Failure,
    string? ArtefactName,
    DateTime? ReplacedAt,
    EncodeTimelineResponder? Timeline,
    EncodeRemake? Remade)
{
    public static EncodeJobResponder Of(EncodeJobView seen)
    {
        ArgumentNullException.ThrowIfNull(seen);

        EncodeJob job = seen.Job;

        return new EncodeJobResponder(
            job.Id.Value,
            job.RecordingId.Wire,
            job.ProfileId.Value,
            job.DestinationId.Value,
            job.OutputRoot.Value,
            job.Status,
            job.Attempt,
            job.QueuedAt,
            job.StartedAt,
            job.EndedAt,
            seen.Codec,
            job.Route?.Ran,
            job.Route is { } route ? new EncodeRouteResponder(route.Asked, route.Ran, route.Swerved) : null,
            job.Headway is { } headway ? new EncodeHeadwayResponder(headway.Portion, WholeSeconds(headway.Left), headway.At) : null,
            WholeSeconds(seen.QuietFor),
            seen.Stalled,
            seen.WaitingForAViewer,
            job.Failure is { } failure ? new EncodeFailureResponder(failure.Failure, failure.Note, failure.NoticedAt) : null,
            job.ArtefactName?.Value,
            job.ReplacedAt,
            job.Timeline is { } timeline ? EncodeTimelineResponder.Of(timeline) : null,
            job.Remade);
    }

    private static int? WholeSeconds(TimeSpan? span)
        => span is { } some ? (int)Math.Min(int.MaxValue, Math.Floor(some.TotalSeconds)) : null;
}

public sealed record EncodeJobListResponder(
    IReadOnlyList<EncodeJobResponder> Items,
    int Total,
    int CurrentPage,
    int LastPage,
    int PerPage)
{
    public static EncodeJobListResponder Of(PaginatedList<EncodeJobView> found)
    {
        ArgumentNullException.ThrowIfNull(found);

        return new EncodeJobListResponder(
            [.. found.Items.Select(EncodeJobResponder.Of)],
            found.Total,
            found.CurrentPage,
            found.LastPage,
            found.PerPage);
    }
}
