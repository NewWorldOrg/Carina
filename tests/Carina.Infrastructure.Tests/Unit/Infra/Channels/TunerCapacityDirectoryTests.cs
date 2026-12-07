using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Infrastructure.Channels;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Channels;

[Trait("Category", "Unit")]
public sealed class TunerCapacityDirectoryTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact]
    public async Task ASatelliteTunerIsOneSeatBothSatelliteSystemsShareRatherThanOneEach()
    {
        TunerCapacity capacity = await ReadAsync([Wanted("adapter0", TunerKind.Satellite)], []);

        Assert.Equal(1, capacity.SeatCount);
        Assert.True(capacity.CanServe(TuneSystem.IsdbSBs));
        Assert.True(capacity.CanServe(TuneSystem.IsdbSCs110));
        Assert.False(capacity.CanSeat(
            new Dictionary<TuneSystem, int> { [TuneSystem.IsdbSBs] = 1, [TuneSystem.IsdbSCs110] = 1 }));
    }

    [Fact]
    public async Task WhatATunerReceivesIsReadFromTheSavedLedgerAndNotFromTheRunningDriver()
    {
        TunerCapacity capacity = await ReadAsync(
            [Wanted("adapter0", TunerKind.Satellite)],
            [new TunerSnapshot("adapter0", TunerKind.Terrestrial, TunerState.Idle)]);

        Assert.True(capacity.CanServe(TuneSystem.IsdbSBs));
        Assert.False(capacity.CanServe(TuneSystem.IsdbT));
    }

    [Fact]
    public async Task ATunerSavedButNotYetLoadedByTheDriverStillHoldsItsSeat()
    {
        TunerCapacity capacity = await ReadAsync([Wanted("adapter0", TunerKind.Terrestrial)], []);

        Assert.Equal(1, capacity.SeatCount);
        Assert.True(capacity.CanServe(TuneSystem.IsdbT));
        Assert.Empty(capacity.Undetermined);
    }

    [Fact]
    public async Task TwoSatelliteTunersAreTwoSeatsAndNotFour()
    {
        TunerCapacity capacity = await ReadAsync(
            [Wanted("adapter0", TunerKind.Satellite), Wanted("adapter1", TunerKind.Satellite)],
            []);

        Assert.Equal(2, capacity.SeatCount);
        Assert.Equal([TuneSystem.IsdbSBs, TuneSystem.IsdbSCs110], capacity.Reachable.Order());
    }

    [Fact]
    public async Task ATunerTakenOutOfServiceHoldsNoSeat()
    {
        TunerCapacity capacity = await ReadAsync(
            [
                Wanted("adapter0", TunerKind.Terrestrial),
                new TunerConfigEntry { DeviceId = "adapter1", Kind = TunerKind.Satellite, Disabled = true },
            ],
            []);

        Assert.Equal(1, capacity.SeatCount);
        Assert.False(capacity.CanServe(TuneSystem.IsdbSBs));
        Assert.Empty(capacity.Undetermined);
    }

    [Fact]
    public async Task ATunerTheRunningDriverHasTurnedOffHoldsNoSeatThoughTheLedgerStillHasItOn()
    {
        TunerCapacity capacity = await ReadAsync(
            [Wanted("adapter0", TunerKind.Terrestrial), Wanted("adapter1", TunerKind.Satellite)],
            [
                new TunerSnapshot("adapter0", TunerKind.Terrestrial, TunerState.Idle),
                new TunerSnapshot("adapter1", TunerKind.Satellite, TunerState.Disabled),
            ]);

        Assert.Equal(1, capacity.SeatCount);
        Assert.False(capacity.CanServe(TuneSystem.IsdbSBs));
        Assert.False(capacity.CanServe(TuneSystem.IsdbSCs110));
        Assert.True(capacity.CanServe(TuneSystem.IsdbT));
    }

    [Fact]
    public async Task ATunerStillDrainingBeforeItTurnsOffKeepsItsSeatUntilItIsReleased()
    {
        TunerCapacity capacity = await ReadAsync(
            [Wanted("adapter1", TunerKind.Satellite)],
            [new TunerSnapshot("adapter1", TunerKind.Satellite, TunerState.Draining)]);

        Assert.True(capacity.CanServe(TuneSystem.IsdbSBs));
    }

    [Fact]
    public async Task ATunerAnOlderDriverNeverDescribedIsUndeterminedRatherThanAbsent()
    {
        TunerCapacity capacity = await ReadAsync([Wanted("adapter0", TunerKind.Unspecified)], []);

        Assert.Equal(0, capacity.SeatCount);
        Assert.Equal("adapter0", Assert.Single(capacity.Undetermined));
    }

    [Fact]
    public async Task AFaultedTunerKeepsItsSeatAndSaysSo()
    {
        TunerCapacity capacity = await ReadAsync(
            [Wanted("adapter0", TunerKind.Terrestrial)],
            [new TunerSnapshot("adapter0", TunerKind.Terrestrial, TunerState.Faulted)]);

        Assert.Equal(1, capacity.SeatCount);
        Assert.Equal(0, capacity.Healthy.SeatCount);
    }

    [Fact]
    public async Task AnIdleTunerIsNotFaulted()
    {
        TunerCapacity capacity = await ReadAsync(
            [Wanted("adapter0", TunerKind.Terrestrial)],
            [new TunerSnapshot("adapter0", TunerKind.Terrestrial, TunerState.Idle)]);

        Assert.Equal(1, capacity.Healthy.SeatCount);
    }

    [Theory]
    [InlineData(TunerState.Idle)]
    [InlineData(TunerState.Busy)]
    [InlineData(TunerState.Draining)]
    public async Task ATunerThatIsMerelyInUseIsNotABrokenOne(TunerState state)
    {
        TunerCapacity capacity = await ReadAsync(
            [Wanted("adapter0", TunerKind.Terrestrial)],
            [new TunerSnapshot("adapter0", TunerKind.Terrestrial, state)]);

        Assert.Equal(1, capacity.Healthy.SeatCount);
    }

    [Fact]
    public async Task ALedgerThatCannotBeReadIsUnknownRatherThanEmpty()
    {
        var driver = new LedgerOnlyDriverClient
        {
            Ledger = DriverCall<TunerLedgerDto>.Unreachable("no socket"),
        };

        Assert.Null(await Directory(driver).ReadAsync(Cancel));
    }

    [Fact]
    public async Task TunersThatCannotBeReadLeaveTheLedgerSeatsStandingWithNothingCalledFaulted()
    {
        var driver = new LedgerOnlyDriverClient
        {
            Ledger = DriverCall<TunerLedgerDto>.Reached(
                new TunerLedgerDto { Tuners = [Wanted("adapter0", TunerKind.Terrestrial)] }),
            Tuners = DriverCall<IReadOnlyList<TunerSnapshot>>.Unreachable("no socket"),
        };

        TunerCapacity capacity = await Directory(driver).ReadAsync(Cancel)
                                 ?? throw new InvalidOperationException("The capacity was expected to be known.");

        Assert.Equal(1, capacity.SeatCount);
        Assert.Equal(1, capacity.Healthy.SeatCount);
    }

    [Fact]
    public async Task SeatsComeBackInAStableOrder()
    {
        TunerCapacity capacity = await ReadAsync(
            [
                Wanted("adapter2", TunerKind.Terrestrial),
                Wanted("adapter0", TunerKind.Unspecified),
                Wanted("adapter1", TunerKind.Unspecified),
            ],
            []);

        Assert.Equal(["adapter0", "adapter1"], capacity.Undetermined);
        Assert.Equal(1, capacity.SeatCount);
    }

    [Fact(DisplayName = "a ledger that cannot be read is a warning with what went wrong once, quiet while it lasts, and said again when it is back")]
    public async Task ALedgerThatCannotBeReadIsSaidOnceAndAgainWhenItIsBack()
    {
        var unreachable = new HttpRequestException("the connection was refused");
        var driver = new LedgerOnlyDriverClient
        {
            Ledger = DriverCall<TunerLedgerDto>.Unreachable("no socket", unreachable),
        };
        var lines = new WrittenLines();
        var told = new TroublesAlreadyTold();

        await new TunerCapacityDirectory(driver, told, lines.For<TunerCapacityDirectory>()).ReadAsync(Cancel);
        await new TunerCapacityDirectory(driver, told, lines.For<TunerCapacityDirectory>()).ReadAsync(Cancel);

        Assert.Equal([LogLevel.Warning, LogLevel.Debug], lines.Everything.Select(line => line.Level));
        Assert.Same(unreachable, lines.Everything[0].Thrown);
        Assert.Equal(DriverCallOutcome.Unreachable, lines.Everything[0].Value("Outcome"));
        Assert.Equal("no socket", lines.Everything[0].Value("Problem"));

        driver.Ledger = DriverCall<TunerLedgerDto>.Reached(new TunerLedgerDto());

        await new TunerCapacityDirectory(driver, told, lines.For<TunerCapacityDirectory>()).ReadAsync(Cancel);
        await new TunerCapacityDirectory(driver, told, lines.For<TunerCapacityDirectory>()).ReadAsync(Cancel);

        Assert.Equal(
            [LogLevel.Warning, LogLevel.Debug, LogLevel.Information],
            lines.Everything.Select(line => line.Level));
        Assert.Equal("The tuner ledger can be read from the driver again.", lines.Everything[2].Text);
    }

    [Fact(DisplayName = "tuners that cannot be read are a warning with what went wrong once, and a ledger that reads says nothing")]
    public async Task TunersThatCannotBeReadAreSaidOnce()
    {
        var unreachable = new HttpRequestException("the connection was refused");
        var driver = new LedgerOnlyDriverClient
        {
            Ledger = DriverCall<TunerLedgerDto>.Reached(
                new TunerLedgerDto { Tuners = [Wanted("adapter0", TunerKind.Terrestrial)] }),
            Tuners = DriverCall<IReadOnlyList<TunerSnapshot>>.Unreachable("no socket", unreachable),
        };
        var lines = new WrittenLines();
        var told = new TroublesAlreadyTold();

        await new TunerCapacityDirectory(driver, told, lines.For<TunerCapacityDirectory>()).ReadAsync(Cancel);
        await new TunerCapacityDirectory(driver, told, lines.For<TunerCapacityDirectory>()).ReadAsync(Cancel);

        Assert.Equal([LogLevel.Warning, LogLevel.Debug], lines.Everything.Select(line => line.Level));
        Assert.Same(unreachable, lines.Everything[0].Thrown);
        Assert.StartsWith("What the tuners are doing could not be read", lines.Everything[0].Text, StringComparison.Ordinal);

        driver.Tuners = DriverCall<IReadOnlyList<TunerSnapshot>>.Reached([]);

        await new TunerCapacityDirectory(driver, told, lines.For<TunerCapacityDirectory>()).ReadAsync(Cancel);

        Assert.Equal(LogLevel.Information, lines.Everything[^1].Level);
        Assert.Equal(3, lines.Everything.Count);
    }

    private static TunerCapacityDirectory Directory(LedgerOnlyDriverClient driver)
        => new(driver, new TroublesAlreadyTold(), NullLogger<TunerCapacityDirectory>.Instance);

    private static TunerConfigEntry Wanted(string deviceId, TunerKind kind)
        => new() { DeviceId = deviceId, Kind = kind };

    private static async Task<TunerCapacity> ReadAsync(
        IReadOnlyList<TunerConfigEntry> ledger,
        IReadOnlyList<TunerSnapshot> tuners)
    {
        var driver = new LedgerOnlyDriverClient
        {
            Ledger = DriverCall<TunerLedgerDto>.Reached(new TunerLedgerDto { Tuners = ledger }),
            Tuners = DriverCall<IReadOnlyList<TunerSnapshot>>.Reached(tuners),
        };

        return await Directory(driver).ReadAsync(Cancel)
               ?? throw new InvalidOperationException("The capacity was expected to be known.");
    }
}
