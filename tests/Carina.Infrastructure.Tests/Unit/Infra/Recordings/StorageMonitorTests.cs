using Carina.Domain.Driver;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class StorageMonitorTests
{
    private static readonly TimeSpan Rest = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task TheFirstPrecheckReachesTheDriver()
    {
        ScriptedDriverClient client = Answering();
        StorageMonitor monitor = Watching(client, new WoundClock(DateTimeOffset.UnixEpoch));

        DriverCall<IReadOnlyList<StorageRootDto>> answer = await monitor.ReadAsync(CancellationToken.None);

        Assert.Equal(1, client.StorageReads);
        Assert.True(answer.TryGetValue(out IReadOnlyList<StorageRootDto>? roots));
        Assert.Equal("recorded", Assert.Single(roots).Name);
    }

    [Fact]
    public async Task DecidingWhetherARootTakesAFileIsNotAskedForTwiceWithinTheRest()
    {
        Assert.Equal(1, await ReadsWithAGapOf(Rest - TimeSpan.FromTicks(1)));
        Assert.Equal(2, await ReadsWithAGapOf(Rest));
        Assert.Equal(2, await ReadsWithAGapOf(Rest + TimeSpan.FromTicks(1)));
    }

    [Fact]
    public async Task TheAnswerHandedOutWhileRestingIsTheOneThatWasHeld()
    {
        ScriptedDriverClient client = Answering();
        StorageMonitor monitor = Watching(client, new WoundClock(DateTimeOffset.UnixEpoch));

        DriverCall<IReadOnlyList<StorageRootDto>> first = await monitor.ReadAsync(CancellationToken.None);
        DriverCall<IReadOnlyList<StorageRootDto>> second = await monitor.ReadAsync(CancellationToken.None);

        Assert.Same(first, second);
    }

    [Fact]
    public async Task ADriverThatCouldNotBeReachedIsRestedForTooRatherThanRetriedAtOnce()
    {
        var client = new ScriptedDriverClient
        {
            StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("The socket was not there."),
        };

        StorageMonitor monitor = Watching(client, new WoundClock(DateTimeOffset.UnixEpoch));

        await monitor.ReadAsync(CancellationToken.None);
        DriverCall<IReadOnlyList<StorageRootDto>> second = await monitor.ReadAsync(CancellationToken.None);

        Assert.Equal(1, client.StorageReads);
        Assert.Equal(DriverCallOutcome.Unreachable, second.Outcome);
    }

    [Fact]
    public async Task OnceTheRestIsOverItIsTheNewAnswerThatIsHandedOut()
    {
        ScriptedDriverClient client = Answering();
        var clock = new WoundClock(DateTimeOffset.UnixEpoch);
        StorageMonitor monitor = Watching(client, clock);

        await monitor.ReadAsync(CancellationToken.None);
        client.StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Reached(
            [new StorageRootDto { Name = "archive", FreeBytes = 5, TotalBytes = 9, Writable = true }]);
        clock.Wind(Rest);

        DriverCall<IReadOnlyList<StorageRootDto>> second = await monitor.ReadAsync(CancellationToken.None);

        Assert.True(second.TryGetValue(out IReadOnlyList<StorageRootDto>? roots));
        Assert.Equal("archive", Assert.Single(roots).Name);
    }

    [Fact]
    public async Task TwoPrechecksThatArriveAtOnceMakeTheDriverWriteOnce()
    {
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedDriverClient client = Answering();
        client.StorageHold = hold;
        StorageMonitor monitor = Watching(client, new WoundClock(DateTimeOffset.UnixEpoch));

        Task<DriverCall<IReadOnlyList<StorageRootDto>>> first = monitor.ReadAsync(CancellationToken.None);
        await client.StorageEntered.Task;

        Task<DriverCall<IReadOnlyList<StorageRootDto>>> second = monitor.ReadAsync(CancellationToken.None);

        hold.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, client.StorageReads);
        Assert.Same(await first, await second);
    }

    [Fact]
    public void ARestOfNoTimeAtAllIsNotAPolicy()
    {
        Assert.Equal(
            "restBetweenReads",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new StorageMonitorSettings(TimeSpan.Zero)).ParamName);

        Assert.Equal(
            "restBetweenReads",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new StorageMonitorSettings(TimeSpan.FromTicks(-1))).ParamName);

        Assert.Equal(
            TimeSpan.FromTicks(1),
            new StorageMonitorSettings(TimeSpan.FromTicks(1)).RestBetweenReads);
    }

    [Fact]
    public void TheRestKeptByDefaultIsAMinute()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), StorageMonitorSettings.Default.RestBetweenReads);
    }

    [Fact(DisplayName = "a caller that will not take an answer older than its own limit makes the driver measure again sooner than the rest")]
    public async Task ACallerMayRefuseAnAnswerOlderThanItsOwnLimit()
    {
        ScriptedDriverClient client = Answering();
        WoundClock clock = new(DateTimeOffset.UnixEpoch);
        StorageMonitor monitor = Watching(client, clock);
        TimeSpan limit = TimeSpan.FromSeconds(5);

        await monitor.ReadAsync(CancellationToken.None);
        clock.Wind(limit - TimeSpan.FromTicks(1));
        await monitor.ReadNoOlderThanAsync(limit, CancellationToken.None);

        Assert.Equal(1, client.StorageReads);

        clock.Wind(TimeSpan.FromTicks(1));
        await monitor.ReadNoOlderThanAsync(limit, CancellationToken.None);
        await monitor.ReadAsync(CancellationToken.None);

        Assert.Equal(2, client.StorageReads);
    }

    [Fact(DisplayName = "what was last measured of a disk is kept while later answers cannot measure it, leave it out, or do not come")]
    public async Task WhatWasLastMeasuredOfADiskIsKept()
    {
        ScriptedDriverClient client = new() { StorageAnswer = Reached(Root("first", 70, 100), Root("second", 30, 100)) };
        WoundClock clock = new(DateTimeOffset.UnixEpoch);
        StorageMonitor monitor = Watching(client, clock);

        Assert.Empty(monitor.LastMeasured);

        await monitor.ReadAsync(CancellationToken.None);

        client.StorageAnswer = Reached(Root("first", 0, 0), Root("third", 5, 9));
        clock.Wind(Rest);
        await monitor.ReadAsync(CancellationToken.None);

        client.StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("The socket was not there.");
        clock.Wind(Rest);
        await monitor.ReadAsync(CancellationToken.None);

        Assert.Equal(
            [("first", 70L), ("second", 30L), ("third", 5L)],
            monitor.LastMeasured.Select(root => (root.Name, root.FreeBytes)).Order());
    }

    [Fact(DisplayName = "a newer measurement of a disk replaces the one kept")]
    public async Task ANewerMeasurementReplacesTheOneKept()
    {
        ScriptedDriverClient client = new() { StorageAnswer = Reached(Root("first", 70, 100)) };
        WoundClock clock = new(DateTimeOffset.UnixEpoch);
        StorageMonitor monitor = Watching(client, clock);

        await monitor.ReadAsync(CancellationToken.None);

        client.StorageAnswer = Reached(Root("first", 40, 100));
        clock.Wind(Rest);
        await monitor.ReadAsync(CancellationToken.None);

        Assert.Equal(40L, Assert.Single(monitor.LastMeasured).FreeBytes);
    }

    private static DriverCall<IReadOnlyList<StorageRootDto>> Reached(params StorageRootDto[] roots)
        => DriverCall<IReadOnlyList<StorageRootDto>>.Reached(roots);

    private static StorageRootDto Root(string name, long free, long total)
        => new() { Name = name, FreeBytes = free, TotalBytes = total, Writable = true };

    private static async Task<int> ReadsWithAGapOf(TimeSpan gap)
    {
        ScriptedDriverClient client = Answering();
        var clock = new WoundClock(DateTimeOffset.UnixEpoch);
        StorageMonitor monitor = Watching(client, clock);

        await monitor.ReadAsync(CancellationToken.None);
        clock.Wind(gap);
        await monitor.ReadAsync(CancellationToken.None);

        return client.StorageReads;
    }

    private static StorageMonitor Watching(ScriptedDriverClient client, WoundClock clock)
        => new(client, clock, new StorageMonitorSettings(Rest));

    private static ScriptedDriverClient Answering()
        => new()
        {
            StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Reached(
                [new StorageRootDto { Name = "recorded", FreeBytes = 1, TotalBytes = 2, Writable = true }]),
        };
}
