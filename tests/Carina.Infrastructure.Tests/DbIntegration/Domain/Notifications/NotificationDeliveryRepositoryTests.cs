using Carina.Domain.Notifications;
using Carina.Infrastructure.Tests.Notifications;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Notifications;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class NotificationDeliveryRepositoryTests(RepositoryDatabase database) : IAsyncLifetime
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Epoch = new(2031, 5, 6, 9, 0, 0, DateTimeKind.Utc);

    private readonly NoticeLedgers ledgers = new(database);

    private readonly ServiceProvider services = database.Infrastructure();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await services.DisposeAsync();

    [Fact(DisplayName = "BR-NS-001: the rows that wait are the queued and the failed, in the order their notices occurred")]
    public async Task TheRowsThatWaitAreTheQueuedAndTheFailedInTheOrderTheirNoticesOccurred()
    {
        await ledgers.EmptyTheNoticesAsync();
        NotificationDestinationId destination = await ledgers.DestinationAsync("Somewhere", Epoch);
        NotificationDeliveryId later = await HeldAsync(destination, Epoch.AddMinutes(3));
        NotificationDeliveryId failed = await HeldAsync(
            destination,
            Epoch.AddMinutes(1),
            delivery => delivery.Fail(NoticeFailure.ServerFailed, Epoch.AddMinutes(2)));
        await HeldAsync(destination, Epoch.AddMinutes(2), delivery => delivery.Deliver(Epoch.AddMinutes(2)));
        await HeldAsync(destination, Epoch, delivery => delivery.GiveUp(NoticeFailure.TooOld));

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        IReadOnlyList<NoticeOnItsWay> waiting = await Deliveries(scope).WaitingAsync(Cancel);

        Assert.Equal([failed, later], waiting.Select(row => row.Delivery.Id));
        Assert.Equal([Epoch.AddMinutes(1), Epoch.AddMinutes(3)], waiting.Select(row => row.Notice.OccurredAt));
    }

    [Fact(DisplayName = "FR-005: the latest rows of one destination come newest first and no more than asked")]
    public async Task TheLatestRowsOfOneDestinationComeNewestFirstAndNoMoreThanAsked()
    {
        await ledgers.EmptyTheNoticesAsync();
        NotificationDestinationId asked = await ledgers.DestinationAsync("Asked", Epoch);
        NotificationDestinationId other = await ledgers.DestinationAsync("Other", Epoch);
        await HeldAsync(asked, Epoch);
        NotificationDeliveryId second = await HeldAsync(asked, Epoch.AddMinutes(1), delivery => delivery.Deliver(Epoch.AddMinutes(1)));
        NotificationDeliveryId third = await HeldAsync(asked, Epoch.AddMinutes(2), delivery => delivery.GiveUp(NoticeFailure.Rejected));
        await HeldAsync(other, Epoch.AddMinutes(3));

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        IReadOnlyList<NoticeOnItsWay> latest = await Deliveries(scope).LatestOfAsync(asked, null, 2, Cancel);

        Assert.Equal([third, second], latest.Select(row => row.Delivery.Id));
        Assert.Equal(
            [NotificationDeliveryState.GivenUp, NotificationDeliveryState.Sent],
            latest.Select(row => row.Delivery.State));
        Assert.Equal(NoticeFailure.Rejected, latest[0].Delivery.LastFailure);
    }

    [Fact(DisplayName = "FR-002: deliveries whose notices occurred and were queued at the same moment are walked a page at a time by their ids, each once")]
    public async Task DeliveriesThatShareBothMomentsAreWalkedByTheirIdsEachOnce()
    {
        await ledgers.EmptyTheNoticesAsync();
        NotificationDestinationId destination = await ledgers.DestinationAsync("Somewhere", Epoch);
        List<NotificationDeliveryId> held = [];

        foreach (int _ in Enumerable.Range(0, 7))
        {
            held.Add(await HeldAsync(destination, Epoch));
        }

        IReadOnlyList<NoticeOnItsWay> walked = await WalkedAsync(destination, 2);

        Assert.Equal(
            held.OrderByDescending(id => id.Value),
            walked.Select(row => row.Delivery.Id));
    }

    [Fact(DisplayName = "FR-002: the deliveries of every destination are walked a page at a time in one order, those that share both moments by their ids, each once")]
    public async Task TheDeliveriesOfEveryDestinationAreWalkedInOneOrderEachOnce()
    {
        await ledgers.EmptyTheNoticesAsync();
        NotificationDestinationId slack = await ledgers.DestinationAsync("Slack", Epoch);
        NotificationDestinationId discord = await ledgers.DestinationAsync("Discord", Epoch);
        List<(NotificationDeliveryId Id, DateTime At)> held = [];

        foreach (int minute in Enumerable.Range(0, 4))
        {
            held.Add((await HeldAsync(slack, Epoch.AddMinutes(minute)), Epoch.AddMinutes(minute)));
            held.Add((await HeldAsync(discord, Epoch.AddMinutes(minute)), Epoch.AddMinutes(minute)));
            held.Add((await HeldAsync(discord, Epoch.AddMinutes(minute)), Epoch.AddMinutes(minute)));
        }

        IReadOnlyList<NoticeOnItsWay> walked = await WalkedAsync(null, 5);

        Assert.Equal(
            held.OrderByDescending(row => row.At).ThenByDescending(row => row.Id.Value).Select(row => row.Id),
            walked.Select(row => row.Delivery.Id));
        Assert.Equal(
            new[] { slack, discord }.OrderBy(id => id.Value),
            walked.Select(row => row.Delivery.DestinationId).Distinct().OrderBy(id => id.Value));
    }

    [Fact(DisplayName = "FR-002: the rows of every destination the ledger answers after a position taken from any of them are exactly the ones the position says come after it")]
    public async Task TheRowsOfEveryDestinationAfterAPositionAreTheOnesThePositionSaysComeAfterIt()
    {
        await ledgers.EmptyTheNoticesAsync();
        NotificationDestinationId slack = await ledgers.DestinationAsync("Slack", Epoch);
        NotificationDestinationId discord = await ledgers.DestinationAsync("Discord", Epoch);

        foreach (int occurred in Enumerable.Range(0, 3))
        {
            foreach (int queued in Enumerable.Range(0, 2))
            {
                await HeldAsync(slack, Epoch.AddMinutes(occurred), queuedAt: Epoch.AddMinutes(occurred + queued));
                await HeldAsync(discord, Epoch.AddMinutes(occurred), queuedAt: Epoch.AddMinutes(occurred + queued));
            }
        }

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        IReadOnlyList<NoticeOnItsWay> every = await Deliveries(scope).LatestOfAsync(null, null, 50, Cancel);

        Assert.Equal(12, every.Count);

        foreach (NoticeOnItsWay row in every)
        {
            NotificationDeliveryCursor position = NotificationDeliveryCursor.Past(row);
            IReadOnlyList<NoticeOnItsWay> after = await Deliveries(scope).LatestOfAsync(null, position, 50, Cancel);

            Assert.Equal(
                every.Where(position.IsAheadOf).Select(held => held.Delivery.Id),
                after.Select(held => held.Delivery.Id));
        }
    }

    [Fact(DisplayName = "FR-002: the rows the ledger answers after a position are exactly the ones the position says come after it, newest first")]
    public async Task TheRowsAfterAPositionAreTheOnesThePositionSaysComeAfterIt()
    {
        await ledgers.EmptyTheNoticesAsync();
        NotificationDestinationId destination = await ledgers.DestinationAsync("Somewhere", Epoch);

        foreach (int occurred in Enumerable.Range(0, 3))
        {
            foreach (int queued in Enumerable.Range(0, 3))
            {
                await HeldAsync(destination, Epoch.AddMinutes(occurred), queuedAt: Epoch.AddMinutes(occurred + queued));
                await HeldAsync(destination, Epoch.AddMinutes(occurred), queuedAt: Epoch.AddMinutes(occurred + queued));
            }
        }

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        IReadOnlyList<NoticeOnItsWay> every = await Deliveries(scope).LatestOfAsync(destination, null, 50, Cancel);

        Assert.Equal(18, every.Count);

        foreach (NoticeOnItsWay row in every)
        {
            NotificationDeliveryCursor position = NotificationDeliveryCursor.Past(row);
            IReadOnlyList<NoticeOnItsWay> after = await Deliveries(scope).LatestOfAsync(destination, position, 50, Cancel);

            Assert.Equal(
                every.Where(position.IsAheadOf).Select(held => held.Delivery.Id),
                after.Select(held => held.Delivery.Id));
        }
    }

    [Fact(DisplayName = "FR-002: a row written between two pages neither repeats nor skips what the first page left, and an older one takes its place in the pages still to come")]
    public async Task ARowWrittenBetweenTwoPagesNeitherRepeatsNorSkips()
    {
        await ledgers.EmptyTheNoticesAsync();
        NotificationDestinationId destination = await ledgers.DestinationAsync("Somewhere", Epoch);
        NotificationDeliveryId oldest = await HeldAsync(destination, Epoch);
        NotificationDeliveryId older = await HeldAsync(destination, Epoch.AddMinutes(2));
        NotificationDeliveryId newer = await HeldAsync(destination, Epoch.AddMinutes(4));
        NotificationDeliveryId newest = await HeldAsync(destination, Epoch.AddMinutes(6));

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        IReadOnlyList<NoticeOnItsWay> first = await Deliveries(scope).LatestOfAsync(destination, null, 2, Cancel);
        NotificationDeliveryId latest = await HeldAsync(destination, Epoch.AddMinutes(8));
        NotificationDeliveryId between = await HeldAsync(destination, Epoch.AddMinutes(1));
        IReadOnlyList<NoticeOnItsWay> second = await Deliveries(scope).LatestOfAsync(
            destination,
            NotificationDeliveryCursor.Past(first[^1]),
            50,
            Cancel);

        Assert.Equal([newest, newer], first.Select(row => row.Delivery.Id));
        Assert.Equal([older, between, oldest], second.Select(row => row.Delivery.Id));
        Assert.DoesNotContain(latest, second.Select(row => row.Delivery.Id));
    }

    [Fact(DisplayName = "FR-002: nothing comes after the oldest delivery of a destination")]
    public async Task NothingComesAfterTheOldestDelivery()
    {
        await ledgers.EmptyTheNoticesAsync();
        NotificationDestinationId destination = await ledgers.DestinationAsync("Somewhere", Epoch);
        await HeldAsync(destination, Epoch.AddMinutes(1));
        await HeldAsync(destination, Epoch);

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        IReadOnlyList<NoticeOnItsWay> every = await Deliveries(scope).LatestOfAsync(destination, null, 50, Cancel);
        IReadOnlyList<NoticeOnItsWay> after = await Deliveries(scope).LatestOfAsync(
            destination,
            NotificationDeliveryCursor.Past(every[^1]),
            50,
            Cancel);

        Assert.Equal(2, every.Count);
        Assert.Empty(after);
    }

    private async Task<IReadOnlyList<NoticeOnItsWay>> WalkedAsync(NotificationDestinationId? destination, int perPage)
    {
        List<NoticeOnItsWay> walked = [];
        NotificationDeliveryCursor? after = null;

        do
        {
            await using AsyncServiceScope scope = services.CreateAsyncScope();
            IReadOnlyList<NoticeOnItsWay> page = await Deliveries(scope).LatestOfAsync(destination, after, perPage, Cancel);
            walked.AddRange(page);
            after = page.Count == perPage ? NotificationDeliveryCursor.Past(page[^1]) : null;
        }
        while (after is not null);

        return walked;
    }

    private async Task<NotificationDeliveryId> HeldAsync(
        NotificationDestinationId destination,
        DateTime occurredAt,
        Action<NotificationDelivery>? turn = null,
        DateTime? queuedAt = null)
    {
        Notice notice = Notice.Take(
            NoticeId.New(),
            NoticeKind.RecordingCompleted,
            Guid.NewGuid(),
            occurredAt,
            new NoticeWords("録画が終わりました", "作り物の番組\n作り物の局", Link: null),
            occurredAt);
        NotificationDelivery delivery = NotificationDelivery.Queue(
            NotificationDeliveryId.New(),
            notice.Id,
            destination,
            queuedAt ?? occurredAt);
        turn?.Invoke(delivery);

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INoticeRepository>().AddAsync(notice, [delivery], Cancel);

        return delivery.Id;
    }

    private static INotificationDeliveryRepository Deliveries(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<INotificationDeliveryRepository>();
}
