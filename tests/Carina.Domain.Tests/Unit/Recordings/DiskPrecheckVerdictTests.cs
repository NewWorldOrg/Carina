using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class DiskPrecheckVerdictTests
{
    private static readonly DateTime Noon = new(2026, 8, 26, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void AVerdictWithNoShortfallFoundRoom()
    {
        DiskPrecheckVerdict verdict = DiskPrecheckVerdict.Of(null, 10, 20, 1);

        Assert.True(verdict.HasRoom);
        Assert.Equal((Int128)10, verdict.EstimatedBytes);
        Assert.Equal(20L, verdict.FreeBytes);
        Assert.Equal(1, verdict.Weighed);
    }

    [Fact]
    public void APrecheckHasLookedAtOneRecordingAtLeast()
    {
        ArgumentOutOfRangeException refusal = Assert.Throws<ArgumentOutOfRangeException>(
            () => DiskPrecheckVerdict.Of(null, 10, 20, 0));

        Assert.Equal("weighed", refusal.ParamName);

        Assert.Equal(
            "weighed",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => DiskPrecheckVerdict.Of(null, 10, 20, -1)).ParamName);

        Assert.Equal(1, DiskPrecheckVerdict.Of(null, 10, 20, 1).Weighed);
    }

    [Fact]
    public void ARecordingWeighsNothingAtTheLightest()
    {
        ArgumentOutOfRangeException refusal = Assert.Throws<ArgumentOutOfRangeException>(
            () => DiskPrecheckVerdict.Of(null, -1, 20, 1));

        Assert.Equal("estimatedBytes", refusal.ParamName);

        Assert.Equal(Int128.Zero, DiskPrecheckVerdict.Of(null, 0, 20, 1).EstimatedBytes);
    }

    [Fact]
    public void AShortfallIsOneOfTheClassesThisVerdictHolds()
    {
        ArgumentOutOfRangeException refusal = Assert.Throws<ArgumentOutOfRangeException>(
            () => DiskPrecheckVerdict.Of((DiskShortfall)0, 10, 20, 1));

        Assert.Equal("shortfall", refusal.ParamName);

        Assert.Equal(
            "shortfall",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => DiskPrecheckVerdict.Of((DiskShortfall)7, 10, 20, 1)).ParamName);

        Assert.Equal(
            DiskShortfall.ShortOfTheEstimate,
            DiskPrecheckVerdict.Of(DiskShortfall.ShortOfTheEstimate, 10, 20, 1).Shortfall);
    }

    [Fact]
    public void AShortfallNamesItselfInAClassTheLedgerAlreadyHolds()
    {
        OutcomeDetail detail = DiskPrecheckVerdict
            .Of(DiskShortfall.NoRoomLeft, 10, 20, 3)
            .Detail(Noon);

        Assert.Equal(RecordingFault.RefusedByDiskPrecheck, detail.Fault);
        Assert.Null(detail.TuneFailure);
        Assert.Equal(Noon, detail.NoticedAt);
        Assert.Contains(detail.Fault, RecordingFaults.ThatCanInterrupt);
    }

    [Theory(DisplayName = "BR-KD-010: a precheck names a shortage only where it measured one; where it could not confirm the disk — no answer, a disk the answer does not name, one not measured, one that cannot be written — it names that and not a shortage")]
    [InlineData(DiskShortfall.NoRoomLeft, RecordingFault.RefusedByDiskPrecheck)]
    [InlineData(DiskShortfall.ShortOfTheEstimate, RecordingFault.RefusedByDiskPrecheck)]
    [InlineData(DiskShortfall.RootsUnknown, RecordingFault.UnconfirmedByDiskPrecheck)]
    [InlineData(DiskShortfall.RootUndeclared, RecordingFault.UnconfirmedByDiskPrecheck)]
    [InlineData(DiskShortfall.RootUnmeasured, RecordingFault.UnconfirmedByDiskPrecheck)]
    [InlineData(DiskShortfall.RootNotWritable, RecordingFault.UnconfirmedByDiskPrecheck)]
    public void APrecheckNamesAShortageOnlyWhereItMeasuredOne(DiskShortfall shortfall, RecordingFault named)
    {
        OutcomeDetail detail = DiskPrecheckVerdict.Of(shortfall, 10, 20, 1).Detail(Noon);

        Assert.Equal(named, detail.Fault);
        Assert.Equal(string.Empty, detail.Note);
        Assert.Equal(Noon, detail.NoticedAt);
        Assert.Contains(detail.Fault, RecordingFaults.ThatCanInterrupt);
    }

    [Fact(DisplayName = "BR-KD-010: every class a precheck can find is named as a shortage or as a disk not confirmed, none is left out")]
    public void EveryClassAPrecheckCanFindIsNamedOneWayOrTheOther()
        => Assert.All(
            Enum.GetValues<DiskShortfall>(),
            shortfall => Assert.Contains(
                DiskPrecheckVerdict.Of(shortfall, 10, 20, 1).Detail(Noon).Fault,
                new[] { RecordingFault.RefusedByDiskPrecheck, RecordingFault.UnconfirmedByDiskPrecheck }));

    [Fact]
    public void NoDetailAPrecheckHandsTheLedgerCarriesWordsOfItsOwn()
    {
        foreach (DiskShortfall shortfall in Enum.GetValues<DiskShortfall>())
        {
            Assert.Equal(
                string.Empty,
                DiskPrecheckVerdict.Of(shortfall, 10, 20, 3).Detail(Noon).Note);
        }
    }

    [Fact]
    public void WhatAPrecheckMeasuredStaysOnTheVerdictAsNumbers()
    {
        DiskPrecheckVerdict verdict = DiskPrecheckVerdict.Of(DiskShortfall.ShortOfTheEstimate, 10, 20, 3);

        Assert.Equal(DiskShortfall.ShortOfTheEstimate, verdict.Shortfall);
        Assert.Equal((Int128)10, verdict.EstimatedBytes);
        Assert.Equal(20L, verdict.FreeBytes);
        Assert.Equal(3, verdict.Weighed);
    }

    [Fact]
    public void APrecheckThatFoundRoomHasNothingToWriteDown()
    {
        Assert.Throws<InvalidOperationException>(
            () => DiskPrecheckVerdict.Of(null, 10, 20, 1).Detail(Noon));
    }
}
