using Carina.Api.Common;
using Carina.Domain.Base;
using Carina.Domain.Notifications;
using Carina.Domain.Programmes;

namespace Carina.Api.Services;

public sealed record ProgrammeWatchAsked(
    ProgrammeId Programme,
    DateTime ProgrammeStartsAt,
    int? LeadMinutes,
    IReadOnlyList<Guid>? Destinations);

public sealed class NotificationWatchService(
    IProgrammeWatchRepository watches,
    ProgrammeWatchDomainService watching,
    INotificationRuleRepository rules,
    IAtomicWrite writes,
    TimeProvider clock,
    ILogger<NotificationWatchService> logger)
{
    private const string UnknownProgramme = "The guide holds no programme of that name starting then.";

    private const string Shadow =
        "That programme is carried as a shadow of a broadcast that belongs to another service, so it is not the entry to be told of.";

    private const string Begun = "Only a programme that has not begun is asked to be told of.";

    private const string NoneTurnedOn = "No destination is turned on. Register one, or turn one on, to be told of a programme.";

    private const string BadDestinations = "A programme is told to at least one destination, each of them registered and turned on.";

    private const string Already = "That programme is already asked to be told of.";

    private const string Unknown = "No programme asked to be told of is held under that id.";

    private const string Settled = "Only a programme that still waits to be told of is withdrawn.";

    private static readonly string BadLead =
        $"A programme is told of {string.Join(", ", NotificationSettings.LeadMinutesOffered)} minutes before it begins.";

    public async Task<ServiceResult<IReadOnlyList<ProgrammeWatch>>> ListAsync(CancellationToken cancellationToken)
        => ServiceResult<IReadOnlyList<ProgrammeWatch>>.Success(await watches.ListAsync(cancellationToken));

    public async Task<ServiceResult<ProgrammeWatch, NotificationFailure>> AskAsync(
        ProgrammeWatchAsked asked,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);

        ProgrammeWatchConsidered considered = await watching.ConsiderAsync(
            asked.Programme,
            asked.ProgrammeStartsAt,
            asked.LeadMinutes,
            cancellationToken);

        if (considered.Candidate is not { } candidate)
        {
            return Refused(considered.Refusal ?? ProgrammeWatchRefusal.NoSuchProgramme);
        }

        ServiceResult<ProgrammeWatch, NotificationFailure> answer = await writes.AllOrNothingAsync(
            async inner =>
            {
                await rules.TakeTurnAsync(inner);

                return await AskInTurnAsync(candidate, asked.Destinations, inner);
            },
            cancellationToken);

        if (answer is { IsSuccess: true, Data: { } watch })
        {
            logger.LogInformation(
                "Programme watch {Watch} was asked for: the programme of network {NetworkId}, service {ServiceId}, event {EventId} "
                + "starting at {StartsAt:o} is told of {LeadMinutes} minute(s) before it begins, to {Destinations} destination(s).",
                watch.Id.Value,
                watch.NetworkId.Value,
                watch.ServiceId.Value,
                watch.EventId.Value,
                watch.StartsAt,
                watch.LeadMinutes,
                watch.Destinations.Count);
        }

        return answer;
    }

    public async Task<ServiceResult<ProgrammeWatch, NotificationFailure>> WithdrawAsync(
        ProgrammeWatchId id,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        Withdrawing withdrawing = await writes.AllOrNothingAsync(
            async inner =>
            {
                await rules.TakeTurnAsync(inner);

                return await WithdrawInTurnAsync(id, inner);
            },
            cancellationToken);

        if (withdrawing.Withdrawal is ProgrammeWatchWithdrawal.Withdrawn)
        {
            logger.LogInformation("Programme watch {Watch} was withdrawn; the programme is not told of.", id.Value);
        }

        return withdrawing.Answer;
    }

    private static ServiceResult<ProgrammeWatch, NotificationFailure> Failure(string message, NotificationFailure failure)
        => ServiceResult<ProgrammeWatch, NotificationFailure>.Failure(message, failure);

    private static ServiceResult<ProgrammeWatch, NotificationFailure> Refused(ProgrammeWatchRefusal refusal)
        => refusal switch
        {
            ProgrammeWatchRefusal.NoSuchProgramme => Failure(UnknownProgramme, NotificationFailure.NoSuchProgramme),
            ProgrammeWatchRefusal.Shadow => Failure(Shadow, NotificationFailure.ProgrammeIsAShadow),
            ProgrammeWatchRefusal.AlreadyBegun => Failure(Begun, NotificationFailure.AlreadyBegun),
            ProgrammeWatchRefusal.LeadNotOffered => Failure(BadLead, NotificationFailure.Refused),
            ProgrammeWatchRefusal.NoDestinationTurnedOn => Failure(NoneTurnedOn, NotificationFailure.NoDestination),
            ProgrammeWatchRefusal.DestinationsNotTurnedOn => Failure(BadDestinations, NotificationFailure.Refused),
            ProgrammeWatchRefusal.AlreadyAsked => Failure(Already, NotificationFailure.AlreadyAsked),
            _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "A programme is refused for a reason this service words."),
        };

    private async Task<ServiceResult<ProgrammeWatch, NotificationFailure>> AskInTurnAsync(
        ProgrammeWatchCandidate candidate,
        IReadOnlyList<Guid>? destinations,
        CancellationToken cancellationToken)
    {
        ProgrammeWatchPlaced placed = await watching.PlaceAsync(candidate, destinations, cancellationToken);

        if (placed.Watch is not { } watch)
        {
            return Refused(placed.Refusal ?? ProgrammeWatchRefusal.AlreadyAsked);
        }

        if (placed.Replaced is { } replaced)
        {
            await watches.RemoveAsync(replaced, cancellationToken);
        }

        await watches.AddAsync(watch, cancellationToken);

        return ServiceResult<ProgrammeWatch, NotificationFailure>.Success(watch);
    }

    private async Task<Withdrawing> WithdrawInTurnAsync(ProgrammeWatchId id, CancellationToken cancellationToken)
    {
        if (await watches.FindAsync(id, cancellationToken) is not { } held)
        {
            return new Withdrawing(Failure(Unknown, NotificationFailure.NoSuchWatch), null);
        }

        ProgrammeWatchWithdrawal withdrawal = held.Withdraw(Now());

        if (withdrawal is ProgrammeWatchWithdrawal.Settled)
        {
            return new Withdrawing(Failure(Settled, NotificationFailure.NotWaiting), withdrawal);
        }

        if (withdrawal is ProgrammeWatchWithdrawal.Withdrawn)
        {
            await watches.SaveAsync(held, cancellationToken);
        }

        return new Withdrawing(ServiceResult<ProgrammeWatch, NotificationFailure>.Success(held), withdrawal);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private sealed record Withdrawing(ServiceResult<ProgrammeWatch, NotificationFailure> Answer, ProgrammeWatchWithdrawal? Withdrawal);
}
