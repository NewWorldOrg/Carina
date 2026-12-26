using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Programmes;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class GuideNamesRepositoryTests(RepositoryDatabase database) : IAsyncLifetime
{
    private static readonly DateTime From = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime To = From.AddDays(6);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "BR-CD-034: the names of the guide and of what was kept of it come together, each once, from every service and with both ends of the days asked for")]
    public async Task TheNamesOfBothComeTogether()
    {
        int network = BroadcastIds.NextNetwork();
        int another = BroadcastIds.NextNetwork();
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        IProgrammeRepository guide = scope.ServiceProvider.GetRequiredService<IProgrammeRepository>();
        IArchivedProgrammeRepository archive = scope.ServiceProvider.GetRequiredService<IArchivedProgrammeRepository>();

        await guide.AbsorbAsync(
            [
                Announced(network, 1, "前の番組", From.AddMicroseconds(-1)),
                Announced(network, 2, "海辺食堂", From),
                Announced(network, 3, "二度の番組", From.AddDays(1)),
                Announced(another, 4, "二度の番組", From.AddDays(2)),
                Announced(another, 5, "深夜の旅", To),
                Announced(another, 6, "後の番組", To.AddMicroseconds(1)),
            ],
            [],
            From,
            Cancel);
        await archive.KeepAsync([Kept(network, 7, "二度の番組", From.AddDays(3)), Kept(another, 8, "昔の番組", From.AddDays(4)), Kept(another, 9, "遠い番組", From.AddDays(-1))], Cancel);

        IReadOnlyList<string> names = await scope.ServiceProvider.GetRequiredService<IGuideNames>().StartingWithinAsync(From, To, Cancel);

        Assert.Equal(["二度の番組", "昔の番組", "海辺食堂", "深夜の旅"], names.Order(StringComparer.Ordinal));
    }

    private static ProgrammeBroadcast Announced(int network, int carried, string name, DateTime starts)
        => new(new ProgrammeId(new NetworkId(network), new ServiceId(1049), new EventId(carried)), new TransportStreamId(network), starts, starts.AddMinutes(30), name, string.Empty, false);

    private static ArchivedProgramme Kept(int network, int carried, string name, DateTime starts)
        => ArchivedProgramme.Rehydrate(new NetworkId(network), new ServiceId(1049), new EventId(carried), starts, starts.AddMinutes(30), name, string.Empty, false, [], [], starts.AddDays(1));
}
