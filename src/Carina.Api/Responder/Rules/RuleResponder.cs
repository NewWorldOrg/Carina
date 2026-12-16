using Carina.Api.Services;
using Carina.Domain.Programmes;
using Carina.Domain.Reservations;
using Carina.Domain.Rules;
using Carina.Infrastructure.Reservations;
using Carina.Infrastructure.Rules;

namespace Carina.Api.Responder.Rules;

public sealed record RuleResponder(
    Guid Id,
    string Name,
    string Query,
    int Priority,
    bool Enabled,
    int MarginBeforeSeconds,
    int MarginAfterSeconds,
    bool EncodeWhenRecorded,
    DateTime CreatedAt)
{
    public static RuleResponder Of(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        return new RuleResponder(
            rule.Id.Value,
            rule.Name,
            rule.Query.Value,
            rule.Priority.Value,
            rule.Enabled,
            rule.MarginBefore.Seconds,
            rule.MarginAfter.Seconds,
            rule.EncodeWhenRecorded,
            rule.CreatedAt);
    }
}

public sealed record RuleListResponder(IReadOnlyList<RuleResponder> Rules, int Total)
{
    public static RuleListResponder Of(IReadOnlyList<Rule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        return new RuleListResponder([.. rules.Select(RuleResponder.Of)], rules.Count);
    }
}

public sealed record RuleSwitchedResponder(RuleResponder Rule, int Withdrawn)
{
    public static RuleSwitchedResponder Of(RuleSwitched switched)
    {
        ArgumentNullException.ThrowIfNull(switched);

        return new RuleSwitchedResponder(RuleResponder.Of(switched.Rule), switched.Withdrawn.Count);
    }
}

public sealed record RuleRetirementResponder(Guid RuleId, int Withdrawn, int Swept)
{
    public static RuleRetirementResponder Of(RuleRetirement retirement)
    {
        ArgumentNullException.ThrowIfNull(retirement);

        return new RuleRetirementResponder(
            retirement.Rule.Id.Value,
            retirement.Withdrawn.Count,
            retirement.Swept.Count);
    }
}

public sealed record RulePreviewTakeResponder(
    string Programme,
    int NetworkId,
    int ServiceId,
    int EventId,
    DateTime StartsAt,
    DateTime? EndsAt,
    string Name,
    bool AlreadyReserved,
    AllocationVerdict? Verdict,
    bool ExcludedAsShadow)
{
    public static RulePreviewTakeResponder Shadow(RuleShadow shadow)
    {
        ArgumentNullException.ThrowIfNull(shadow);

        ProgrammeMatch programme = shadow.Programme;

        return new RulePreviewTakeResponder(
            Naming(programme),
            programme.NetworkId.Value,
            programme.ServiceId.Value,
            programme.EventId.Value,
            programme.StartsAt,
            programme.EndsAt,
            programme.Name,
            shadow.AlreadyReserved,
            null,
            true);
    }

    public static string Naming(ProgrammeMatch programme)
    {
        ArgumentNullException.ThrowIfNull(programme);

        return $"{programme.NetworkId.Value}-{programme.ServiceId.Value}-{programme.EventId.Value}";
    }
}

public sealed record RulePreviewResponder(
    IReadOnlyList<RulePreviewTakeResponder> Takes,
    int Matched,
    int Making,
    int AlreadyReserved,
    int Contended,
    int ContendedAltogether,
    int ExcludedAsShadows,
    int SeatsLeftOut,
    int ExcludedAsMoved)
{
    public static RulePreviewResponder Of(RuleRehearsal rehearsal)
    {
        ArgumentNullException.ThrowIfNull(rehearsal);

        Dictionary<(int NetworkId, int ServiceId, int EventId, DateTime ProgrammeStartsAt), Reservation> making =
            rehearsal.Making.ToDictionary(
                reservation => (
                    reservation.NetworkId.Value,
                    reservation.ServiceId.Value,
                    reservation.EventId.Value,
                    reservation.ProgrammeStartsAt));

        return new RulePreviewResponder(
            [
                .. rehearsal.Taking.Select(take => Took(take, making, rehearsal.Settled)),
                .. rehearsal.Shadowed.Select(RulePreviewTakeResponder.Shadow),
            ],
            rehearsal.Taking.Count,
            rehearsal.Making.Count,
            rehearsal.Taking.Count - rehearsal.Making.Count,
            rehearsal.Making.Count(reservation => Verdict(reservation, rehearsal.Settled)
                is AllocationVerdict.Contended),
            rehearsal.Settled.Settled ? rehearsal.Settled.Plan.Contended.Count : 0,
            rehearsal.Shadowed.Count,
            rehearsal.Settled.Settled ? rehearsal.Settled.SeatsLeftOut : 0,
            rehearsal.Moved);
    }

    private static RulePreviewTakeResponder Took(
        RuleMatch take,
        IReadOnlyDictionary<(int, int, int, DateTime), Reservation> making,
        SchedulingRun settled)
    {
        (int, int, int, DateTime) naming = (
            take.Programme.NetworkId.Value,
            take.Programme.ServiceId.Value,
            take.Programme.EventId.Value,
            take.Programme.StartsAt);

        return new RulePreviewTakeResponder(
            RulePreviewTakeResponder.Naming(take.Programme),
            take.Programme.NetworkId.Value,
            take.Programme.ServiceId.Value,
            take.Programme.EventId.Value,
            take.Programme.StartsAt,
            take.Programme.EndsAt,
            take.Programme.Name,
            !making.ContainsKey(naming),
            making.TryGetValue(naming, out Reservation? proposed) ? Verdict(proposed, settled) : null,
            false);
    }

    private static AllocationVerdict? Verdict(Reservation proposed, SchedulingRun settled)
        => settled.Settled && settled.Plan.Answers(proposed.Id) ? settled.Plan.For(proposed.Id).Verdict : null;
}

public sealed record RuleImpactResponder(
    int Making,
    int Withdrawing,
    int Sweeping,
    int ChangingHands,
    int ExcludedAsShadows,
    int ExcludedAsMoved)
{
    public static RuleImpactResponder Of(RuleRehearsal rehearsal)
    {
        ArgumentNullException.ThrowIfNull(rehearsal);

        return new RuleImpactResponder(
            rehearsal.Making.Count,
            rehearsal.Withdrawing.Count,
            rehearsal.Sweeping.Count,
            rehearsal.ChangingHands.Count,
            rehearsal.Shadowed.Count,
            rehearsal.Moved);
    }
}

public sealed record RuleApplicationResponder(
    Guid ApplyId,
    long Revision,
    int Read,
    int Made,
    int Refused,
    int Withdrawn,
    int TurnedOff,
    int Faulted,
    int ExcludedAsMoved)
{
    public static RuleApplicationResponder Of(RuleApplyRun run, RuleApplicationRun applied)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(applied);

        return new RuleApplicationResponder(
            run.ApplyId,
            run.Pass.Revision,
            applied.Read,
            applied.Made.Count,
            applied.Refused.Count,
            applied.Withdrawn.Count,
            applied.TurnedOff.Count,
            applied.Faulted.Count,
            applied.Moved);
    }
}

public sealed record RuleApplicationRefusedResponder(
    RuleApplyRefusal Refusal,
    Guid? RunningApplyId,
    DateTimeOffset? NotBefore)
{
    public static RuleApplicationRefusedResponder Of(RuleApplyVerdict verdict)
    {
        ArgumentNullException.ThrowIfNull(verdict);

        return new RuleApplicationRefusedResponder(
            verdict.Refusal,
            verdict.RunningId,
            verdict.NotBefore is null ? null : new DateTimeOffset(verdict.NotBefore.Value, TimeSpan.Zero));
    }
}
