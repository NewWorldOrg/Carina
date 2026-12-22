using Carina.Domain.Encodings;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualityStandingsTests
{
    private static readonly DateTime Noon = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    private static readonly EncodeQualityCase OnTheCard = new(
        "6.1",
        EncodeEncoder.Nvenc,
        EncodeCodec.H265,
        EncodeResolution.AsSource,
        Deinterlace.EveryField);

    private static readonly EncodeQualityCase OnTheProcessor = new(
        "6.1",
        EncodeEncoder.Software,
        EncodeCodec.H264,
        EncodeResolution.AsSource,
        Deinterlace.EveryField);

    [Fact(DisplayName = "what the processor encodes, and a machine that can encode nothing, are never due and stand as not measured")]
    public void WhatIsNotMeasuredIsNeverDue()
    {
        Assert.False(EncodeQualityStandings.IsDue(OnTheProcessor, [], Noon));
        Assert.False(EncodeQualityStandings.IsDue(null, [], Noon));
        Assert.Equal(EncodeQualityState.NotMeasured, EncodeQualityStandings.Of(OnTheProcessor, [], true, true, Noon).State);
        Assert.Equal(EncodeQualityState.NotMeasured, EncodeQualityStandings.Of(null, [], false, true, Noon).State);
    }

    [Fact(DisplayName = "while the version of the programme cannot be read nothing is due, and the case waits")]
    public void WhileTheVersionCannotBeReadNothingIsDue()
    {
        var unread = new EncodeQualityCase(
            EncodeQualityCase.VersionUnread,
            EncodeEncoder.Nvenc,
            EncodeCodec.H265,
            EncodeResolution.AsSource,
            Deinterlace.EveryField);
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(unread, Noon.AddMinutes(-1));

        Assert.False(unread.IsRead);
        Assert.True(OnTheCard.IsRead);
        Assert.False(EncodeQualityStandings.IsDue(unread, [], Noon));
        Assert.False(EncodeQualityStandings.IsDue(unread, [asked], Noon));
        Assert.Equal(
            new EncodeQualityStanding(EncodeQualityState.Waiting, null, EncodeQualityReason.ProgrammeVersionUnread),
            EncodeQualityStandings.Of(unread, [], false, true, Noon));
    }

    [Fact(DisplayName = "a case with no result is due and waits")]
    public void ACaseWithNoResultIsDue()
    {
        Assert.True(EncodeQualityStandings.IsDue(OnTheCard, [], Noon));

        EncodeQualityStanding standing = EncodeQualityStandings.Of(OnTheCard, [], false, true, Noon);

        Assert.Equal(EncodeQualityState.Waiting, standing.State);
        Assert.Null(standing.Settled);
    }

    [Fact(DisplayName = "a case that was measured is not due and stands as measured with its result")]
    public void ACaseThatWasMeasuredIsNotDue()
    {
        EncodeQualityMeasurement measured = Measured(Noon.AddDays(-30));

        Assert.False(EncodeQualityStandings.IsDue(OnTheCard, [measured], Noon));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Measured, measured, null), EncodeQualityStandings.Of(OnTheCard, [measured], false, true, Noon));
    }

    [Fact(DisplayName = "a measured case that was asked for again is due, waits, and still shows the result it has")]
    public void AMeasuredCaseAskedForAgainIsDue()
    {
        EncodeQualityMeasurement measured = Measured(Noon.AddDays(-30));
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(OnTheCard, Noon.AddMinutes(-1));

        Assert.True(EncodeQualityStandings.IsDue(OnTheCard, [asked, measured], Noon));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Waiting, measured, null), EncodeQualityStandings.Of(OnTheCard, [asked, measured], false, true, Noon));
    }

    [Fact(DisplayName = "a failure is left alone for a day and is due again after it")]
    public void AFailureIsLeftAloneForADay()
    {
        EncodeQualityMeasurement failed = EncodeQualityMeasurement.Failed(OnTheCard, Noon, EncodeQualityReason.ProgrammeFailed);
        DateTime justBefore = Noon.AddHours(24).AddSeconds(-1);
        DateTime aDayOn = Noon.AddHours(24);

        Assert.False(EncodeQualityStandings.IsDue(OnTheCard, [failed], justBefore));
        Assert.True(EncodeQualityStandings.IsDue(OnTheCard, [failed], aDayOn));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Failed, failed, EncodeQualityReason.ProgrammeFailed), EncodeQualityStandings.Of(OnTheCard, [failed], false, true, justBefore));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Waiting, failed, null), EncodeQualityStandings.Of(OnTheCard, [failed], false, true, aDayOn));
    }

    [Fact(DisplayName = "a failure asked about again is due at once")]
    public void AFailureAskedAboutAgainIsDueAtOnce()
    {
        EncodeQualityMeasurement failed = EncodeQualityMeasurement.Failed(OnTheCard, Noon.AddMinutes(-5), EncodeQualityReason.ProgrammeFailed);
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(OnTheCard, Noon.AddMinutes(-1));

        Assert.True(EncodeQualityStandings.IsDue(OnTheCard, [asked, failed], Noon));
    }

    [Fact(DisplayName = "a machine that had no sample is looked at again every time, and stands as having none until it has")]
    public void AMachineThatHadNoSampleIsLookedAtAgain()
    {
        EncodeQualityMeasurement none = EncodeQualityMeasurement.NoSample(OnTheCard, Noon.AddMinutes(-1));

        Assert.True(EncodeQualityStandings.IsDue(OnTheCard, [none], Noon));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.NoSample, none, null), EncodeQualityStandings.Of(OnTheCard, [none], false, true, Noon));
    }

    [Fact(DisplayName = "while a measurement runs the case stands as measuring, beside the result it had before")]
    public void WhileAMeasurementRunsTheCaseStandsAsMeasuring()
    {
        EncodeQualityMeasurement measured = Measured(Noon.AddDays(-30));
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(OnTheCard, Noon.AddMinutes(-1));

        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Measuring, measured, null), EncodeQualityStandings.Of(OnTheCard, [asked, measured], true, true, Noon));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Measuring, null, null), EncodeQualityStandings.Of(OnTheCard, [], true, true, Noon));
    }

    [Fact(DisplayName = "a case that waits where this process holds no output root says so, and says nothing of it once it need not be measured")]
    public void ACaseThatWaitsWithNoOutputRootSaysSo()
    {
        EncodeQualityMeasurement measured = Measured(Noon.AddDays(-30));
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(OnTheCard, Noon.AddMinutes(-1));

        Assert.Equal(
            new EncodeQualityStanding(EncodeQualityState.Waiting, null, EncodeQualityReason.OutputRootNotHeld),
            EncodeQualityStandings.Of(OnTheCard, [], false, false, Noon));
        Assert.Equal(
            new EncodeQualityStanding(EncodeQualityState.Waiting, measured, EncodeQualityReason.OutputRootNotHeld),
            EncodeQualityStandings.Of(OnTheCard, [asked, measured], false, false, Noon));
        Assert.Equal(
            new EncodeQualityStanding(EncodeQualityState.Measured, measured, null),
            EncodeQualityStandings.Of(OnTheCard, [measured], false, false, Noon));
    }

    [Fact(DisplayName = "the reason of a failure is not carried over: once the case waits to be tried again or is being measured, no reason stands")]
    public void TheReasonOfAFailureIsNotCarriedOver()
    {
        EncodeQualityMeasurement failed = EncodeQualityMeasurement.Failed(OnTheCard, Noon.AddDays(-2), EncodeQualityReason.NoReading);

        Assert.Null(EncodeQualityStandings.Of(OnTheCard, [failed], false, true, Noon).Reason);
        Assert.Null(EncodeQualityStandings.Of(OnTheCard, [failed], true, true, Noon).Reason);
        Assert.Equal(EncodeQualityReason.NoReading, EncodeQualityStandings.Of(OnTheCard, [failed], false, true, Noon.AddDays(-2).AddHours(1)).Reason);
    }

    [Fact(DisplayName = "a measured case that had to settle for the finest value says the baseline was not reached")]
    public void AMeasuredCaseBelowTheBaselineSaysSo()
    {
        EncodeQualityMeasurement below = EncodeQualityMeasurement.Measured(OnTheCard, Noon.AddDays(-1), EncodeQualityMeasurementTests.Searched(null, [-0.6, -0.5]));

        Assert.Equal(
            new EncodeQualityStanding(EncodeQualityState.Measured, below, EncodeQualityReason.BelowTheBaseline),
            EncodeQualityStandings.Of(OnTheCard, [below], false, true, Noon));
    }

    [Fact(DisplayName = "the value a case encodes with is its own newest result, else the last result of the same shape whatever it was measured with, else what the profile of that shape already stands at, else the default")]
    public void TheValueACaseEncodesWith()
    {
        EncodeQualityMeasurement own = Measured(Noon.AddDays(-2), 22);
        EncodeQualityMeasurement ofTheShape = Measured(Noon.AddDays(-1), 28);
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(OnTheCard, Noon);

        var standing = new ConstantQuantiser(30);

        Assert.Equal(22, EncodeQualityStandings.InUse([asked, own], ofTheShape, standing));
        Assert.Equal(28, EncodeQualityStandings.InUse([asked], ofTheShape, standing));
        Assert.Equal(28, EncodeQualityStandings.InUse([], ofTheShape, null));
        Assert.Equal(30, EncodeQualityStandings.InUse([asked], null, standing));
        Assert.Equal(EncodeProfileDefaults.Quantiser, EncodeQualityStandings.InUse([asked], null, null));
        Assert.Equal(EncodeProfileDefaults.Quantiser, EncodeQualityStandings.InUse([], null, null));
    }

    [Fact(DisplayName = "the value in use is the newest one measured, whatever was asked or failed after it")]
    public void TheValueInUseIsTheNewestOneMeasured()
    {
        EncodeQualityMeasurement older = Measured(Noon.AddDays(-30), 22);
        EncodeQualityMeasurement newer = Measured(Noon.AddDays(-2), 24);
        EncodeQualityMeasurement failed = EncodeQualityMeasurement.Failed(OnTheCard, Noon.AddDays(-1), EncodeQualityReason.ProgrammeFailed);
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(OnTheCard, Noon);

        Assert.Equal(24, EncodeQualityStandings.Quantiser([asked, failed, newer, older]));
        Assert.Null(EncodeQualityStandings.Quantiser([asked, failed]));
        Assert.Null(EncodeQualityStandings.Quantiser([]));
    }

    private static EncodeQualityMeasurement Measured(DateTime at, int quantiser = 24)
        => EncodeQualityMeasurement.Measured(OnTheCard, at, EncodeQualityMeasurementTests.Searched(quantiser, [-0.5, -0.5]));
}
