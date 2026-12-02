using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Domain.Notifications;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Api.Tests.DbIntegration.App.Notifications;

[Collection(AppDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class NotificationDeliveryServiceTests(AppDatabase database) : IAsyncLifetime
{
    private static readonly DateTime Noon = NotificationWrites.Noon;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly NotificationWrites writes = new(database);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await writes.DisposeAsync();

    [Theory(DisplayName = "FR-002: following the next of each page walks every delivery of a destination once, newest first, and the last page has no next")]
    [InlineData(7, 3, 3)]
    [InlineData(6, 3, 2)]
    [InlineData(2, 3, 1)]
    [InlineData(0, 3, 1)]
    public async Task FollowingTheNextOfEachPageWalksEveryDeliveryOnce(int held, int perPage, int pages)
    {
        await writes.EmptyAsync();
        NotificationDestinationId destination = await writes.RegisteredAsync("Somewhere");
        NotificationDestinationId other = await writes.RegisteredAsync("Elsewhere");
        List<NotificationDeliveryId> told = [];

        foreach (int minute in Enumerable.Range(0, held))
        {
            told.Add(await writes.ToldAtAsync(Noon.AddMinutes(-minute / 2), destination));
            await writes.ToldAtAsync(Noon.AddMinutes(-minute), other);
        }

        List<NotificationDeliveriesListed> walked = await WalkedAsync(destination, perPage);

        Assert.Equal(pages, walked.Count);
        Assert.All(walked, page => Assert.Equal(perPage, page.PerPage));
        Assert.All(walked[..^1], page => Assert.NotNull(page.Next));
        Assert.Null(walked[^1].Next);
        Assert.Equal(
            told.Select((id, index) => (id, index)).OrderBy(pair => pair.index / 2).ThenByDescending(pair => pair.id.Value).Select(pair => pair.id),
            walked.SelectMany(page => page.Deliveries).Select(row => row.Delivery.Id));
    }

    [Theory(DisplayName = "FR-002: following the next of each page walks every delivery of every destination once, newest first, and the last page has no next")]
    [InlineData(7, 3, 5)]
    [InlineData(3, 3, 2)]
    [InlineData(0, 3, 1)]
    public async Task FollowingTheNextOfEachPageWalksEveryDeliveryOfEveryDestinationOnce(int held, int perPage, int pages)
    {
        await writes.EmptyAsync();
        NotificationDestinationId slack = await writes.RegisteredAsync("Somewhere");
        NotificationDestinationId discord = await writes.RegisteredAsync("Elsewhere");
        List<(NotificationDeliveryId Id, int Minute)> told = [];

        foreach (int minute in Enumerable.Range(0, held))
        {
            told.Add((await writes.ToldAtAsync(Noon.AddMinutes(-minute), slack), minute));
            told.Add((await writes.ToldAtAsync(Noon.AddMinutes(-minute), discord), minute));
        }

        List<NotificationDeliveriesListed> walked = await WalkedAsync(null, perPage);

        Assert.Equal(pages, walked.Count);
        Assert.All(walked[..^1], page => Assert.NotNull(page.Next));
        Assert.Null(walked[^1].Next);
        Assert.Equal(
            told.OrderBy(row => row.Minute).ThenByDescending(row => row.Id.Value).Select(row => row.Id),
            walked.SelectMany(page => page.Deliveries).Select(row => row.Delivery.Id));
    }

    private async Task<List<NotificationDeliveriesListed>> WalkedAsync(NotificationDestinationId? destination, int perPage)
    {
        List<NotificationDeliveriesListed> walked = [];
        NotificationDeliveryCursor? after = null;

        do
        {
            await using AsyncServiceScope scope = writes.Scope();
            ServiceResult<NotificationDeliveriesListed, NotificationFailure> answer = await scope.ServiceProvider
                .GetRequiredService<NotificationDeliveryService>()
                .LatestOfAsync(destination, perPage, after, Cancel);

            Assert.True(answer.IsSuccess);
            walked.Add(answer.Data!);
            after = answer.Data!.Next;
        }
        while (after is not null && walked.Count <= 10);

        return walked;
    }
}
