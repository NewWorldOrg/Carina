using Carina.Domain.Notifications;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Notifications;

public sealed record NotificationIntake(int Seen, int Taken, int Queued);

public sealed class NotificationIntakeRound(
    NotificationIntakeDomainService intake,
    INoticeRepository notices,
    INotificationRuleRepository rules,
    INotificationDestinationRepository destinations,
    NotificationIntakeSettings settings,
    NoticeLinkBase links,
    LooksThatFailed failed,
    ILogger<NotificationIntakeRound> logger)
{
    private const string Looks = "notice-intake";

    public async Task<NotificationIntake> TakeAsync(CancellationToken cancellationToken)
    {
        NoticeHappenings found = await intake.FreshAsync(settings.LooksBack, cancellationToken);
        DateTime now = found.At;

        TellOfWhatIsNoLongerFound(found.Fresh);

        if (found.Fresh.Count is 0)
        {
            return new NotificationIntake(found.Seen, 0, 0);
        }

        IReadOnlyList<NotificationRule> ruleSets = await rules.ListAsync(cancellationToken);
        IReadOnlyList<NotificationDestination> known = await destinations.ListAsync(cancellationToken);
        int taken = 0;
        int queued = 0;

        foreach (NoticeHappening happening in found.Fresh)
        {
            int? delivered = await TakeAsync(happening, ruleSets, known, now, cancellationToken);

            taken += delivered is null ? 0 : 1;
            queued += delivered ?? 0;
        }

        return new NotificationIntake(found.Seen, taken, queued);
    }

    private void TellOfWhatIsNoLongerFound(IReadOnlyList<NoticeHappening> fresh)
    {
        HashSet<(string Kind, Guid Source)> still = [.. fresh.Select(happening => (happening.Kind.ToString(), happening.SourceId))];

        foreach (FailedLook gone in failed.KeepOnly(Looks, still))
        {
            logger.LogWarning(
                gone.Last,
                "A {Kind} notice from row {Source} was never taken: it failed {Failures} look(s), the last of them with what "
                + "is attached, and is no longer among what a look finds.",
                gone.Kind,
                gone.Source,
                gone.Failures);
        }
    }

    private async Task<int?> TakeAsync(
        NoticeHappening happening,
        IReadOnlyList<NotificationRule> ruleSets,
        IReadOnlyList<NotificationDestination> known,
        DateTime now,
        CancellationToken cancellationToken)
    {
        int? queued;

        try
        {
            Notice notice = Notice.Take(
                NoticeId.New(),
                happening.Kind,
                happening.SourceId,
                happening.OccurredAt,
                NoticeWording.Of(happening, links),
                now);
            List<NotificationDelivery> deliveries =
            [
                .. NoticeRouting.DestinationsFor(happening.Kind, ruleSets, known)
                    .Select(destination => NotificationDelivery.Queue(NotificationDeliveryId.New(), notice.Id, destination, now)),
            ];

            queued = await notices.AddAsync(notice, deliveries, cancellationToken) ? deliveries.Count : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
        {
            FailedLookCount count = failed.Failed(Looks, happening.Kind.ToString(), happening.SourceId, failure);

            logger.Log(
                count.IsNews ? LogLevel.Error : LogLevel.Debug,
                failure,
                "A {Kind} notice from row {Source} could not be taken; the others of this look are unaffected. "
                + "That is failed look {Failures} of it, and it is looked at again.",
                happening.Kind,
                happening.SourceId,
                count.Failures);

            return null;
        }

        if (failed.Recovered(Looks, happening.Kind.ToString(), happening.SourceId) is { } before)
        {
            logger.LogInformation(
                "A {Kind} notice from row {Source} could be taken again, after {Failures} failed look(s).",
                happening.Kind,
                happening.SourceId,
                before);
        }

        return queued;
    }
}
