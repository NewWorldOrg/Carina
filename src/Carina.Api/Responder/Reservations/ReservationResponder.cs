using Carina.Api.Common;
using Carina.Api.Responder.Epg;
using Carina.Api.Services;
using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

namespace Carina.Api.Responder.Reservations;

public sealed record ReservationProgrammeResponder(
    string Id,
    int NetworkId,
    int ServiceId,
    int EventId,
    DateTime StartsAt,
    string Name,
    string Summary,
    string Extended,
    IReadOnlyList<ProgrammeGenreResponder> Genres,
    DateTime CapturedAt);

public sealed record ReservationWindowResponder(
    DateTime StartAt,
    DateTime EndAt,
    bool EndAtConfirmed,
    int MarginBeforeSeconds,
    int MarginAfterSeconds,
    DateTime EffectiveStartAt,
    DateTime EffectiveEndAt);

public sealed record ReservationDivergedFieldResponder(
    DivergedField Field,
    string? Before,
    string? After,
    DateTime DetectedAt)
{
    public static ReservationDivergedFieldResponder Of(EpgDivergence divergence)
    {
        ArgumentNullException.ThrowIfNull(divergence);

        return new ReservationDivergedFieldResponder(
            divergence.Field,
            divergence.Before,
            divergence.After,
            divergence.DetectedAt);
    }
}

public sealed record ReservationDivergenceResponder(
    bool Diverged,
    IReadOnlyList<ReservationDivergedFieldResponder> Detail,
    bool ProgrammeMissing,
    DateTime? AcknowledgedAt);

public sealed record ReservationReceptionResponder(bool Unavailable, DateTime? Since);

public sealed record ReservationBroadcastGroupResponder(string? Key, BroadcastGroupRole Role);

public sealed record ReservationRecordedInsteadResponder(Guid Id, string Title);

public sealed record ReservationEndedWithoutResponder(
    ReservationEndingKind Kind,
    TuneFailureKind? TuneFailure,
    RetryGiveUp? GaveUpBecause,
    ReservationRecordedInsteadResponder? RecordedInstead,
    DateTime At)
{
    public static ReservationEndedWithoutResponder? Of(ReservationEnding? ending)
        => ending is null
            ? null
            : new ReservationEndedWithoutResponder(
                ending.Kind,
                ending.TuneFailure,
                ending.GaveUpBecause,
                ending is { RecordedInstead: { } id, RecordedInsteadTitle: { } title }
                    ? new ReservationRecordedInsteadResponder(id, title)
                    : null,
                ending.At);
}

public sealed record ReservationResponder(
    Guid Id,
    ReservationProgrammeResponder Programme,
    ReservationOrigin Origin,
    Guid? RuleId,
    int Priority,
    bool EncodeWhenRecorded,
    ReservationWindowResponder Window,
    ReservationStanding Standing,
    DateTime? StartedAt,
    RecordingOutcome? RecordingOutcome,
    ReservationReceptionResponder Reception,
    ReservationDivergenceResponder Epg,
    ReservationBroadcastGroupResponder BroadcastGroup,
    ReservationCancellation? Cancellation,
    DateTime CreatedAt,
    ReservationEndedWithoutResponder? EndedWithout)
{
    public static ReservationResponder Of(Reservation reservation)
    {
        ArgumentNullException.ThrowIfNull(reservation);

        return new ReservationResponder(
            reservation.Id.Value,
            new ReservationProgrammeResponder(
                ProgrammeIdText.Of(reservation.Programme.Id),
                reservation.NetworkId.Value,
                reservation.ServiceId.Value,
                reservation.EventId.Value,
                reservation.ProgrammeStartsAt,
                reservation.SnapshotName,
                reservation.SnapshotSummary,
                reservation.SnapshotExtended,
                [.. reservation.SnapshotGenres.Select(ProgrammeGenreResponder.Of)],
                reservation.CapturedAt),
            reservation.IsRuleBorn ? ReservationOrigin.ByRule : ReservationOrigin.ByHand,
            reservation.RuleId?.Value,
            reservation.Priority.Value,
            reservation.EncodeWhenRecorded,
            new ReservationWindowResponder(
                reservation.StartAt,
                reservation.EndAt,
                reservation.EndAtConfirmed,
                reservation.MarginBefore.Seconds,
                reservation.MarginAfter.Seconds,
                reservation.EffectiveStartAt,
                reservation.EffectiveEndAt),
            reservation.Standing,
            reservation.StartedAt,
            reservation.RecordingOutcome,
            new ReservationReceptionResponder(
                reservation.ReceptionUnavailable,
                reservation.ReceptionUnavailableSince),
            new ReservationDivergenceResponder(
                reservation.EpgDiverged,
                [.. reservation.EpgDivergences.Select(ReservationDivergedFieldResponder.Of)],
                reservation.EpgMissing,
                reservation.AcknowledgedAt),
            new ReservationBroadcastGroupResponder(
                reservation.BroadcastGroupKey?.Value,
                reservation.BroadcastGroupRole),
            reservation.Cancellation,
            reservation.CreatedAt,
            ReservationEndedWithoutResponder.Of(reservation.EndedWithout));
    }
}

public sealed record ReservationListResponder(
    IReadOnlyList<ReservationResponder> Items,
    int Total,
    int CurrentPage,
    int LastPage,
    int PerPage)
{
    public static ReservationListResponder Of(PaginatedList<Reservation> found)
    {
        ArgumentNullException.ThrowIfNull(found);

        return new ReservationListResponder(
            [.. found.Items.Select(ReservationResponder.Of)],
            found.Total,
            found.CurrentPage,
            found.LastPage,
            found.PerPage);
    }
}

public sealed record ReservationPrimaryResponder(string Programme, DateTime StartsAt)
{
    public static ReservationPrimaryResponder Of(Programme programme)
    {
        ArgumentNullException.ThrowIfNull(programme);

        return new ReservationPrimaryResponder(ProgrammeIdText.Of(programme.Id), programme.StartsAt);
    }
}

public sealed record ReservationRefusedResponder(ReservationFailure Refusal, ReservationPrimaryResponder? Primary)
{
    public static ReservationRefusedResponder Of(ReservationFailure refusal, Programme? primary)
        => new(refusal, primary is null ? null : ReservationPrimaryResponder.Of(primary));
}

public sealed record ReservationSettlementResponder(
    ReservationResponder Reservation,
    AllocationVerdict? Verdict,
    IReadOnlyList<ReservationResponder> Instead,
    int SeatsLeftOut,
    IReadOnlyList<ReservationResponder> Displaced)
{
    public static ReservationSettlementResponder Of(ReservationSettlement settlement)
    {
        ArgumentNullException.ThrowIfNull(settlement);

        return new ReservationSettlementResponder(
            ReservationResponder.Of(settlement.Reservation),
            settlement.Verdict,
            [.. settlement.Instead.Select(ReservationResponder.Of)],
            settlement.SeatsLeftOut,
            [.. settlement.Displaced.Select(ReservationResponder.Of)]);
    }
}
