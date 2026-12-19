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
        Assert.Equal(EncodeQualityState.NotMeasured, EncodeQualityStandings.Of(OnTheProcessor, [], true, Noon).State);
        Assert.Equal(EncodeQualityState.NotMeasured, EncodeQualityStandings.Of(null, [], false, Noon).State);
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
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Waiting, null), EncodeQualityStandings.Of(unread, [], false, Noon));
    }

    [Fact(DisplayName = "a case with no result is due and waits")]
    public void ACaseWithNoResultIsDue()
    {
        Assert.True(EncodeQualityStandings.IsDue(OnTheCard, [], Noon));

        EncodeQualityStanding standing = EncodeQualityStandings.Of(OnTheCard, [], false, Noon);

        Assert.Equal(EncodeQualityState.Waiting, standing.State);
        Assert.Null(standing.Settled);
    }

    [Fact(DisplayName = "a case that was measured is not due and stands as measured with its result")]
    public void ACaseThatWasMeasuredIsNotDue()
    {
        EncodeQualityMeasurement measured = Measured(Noon.AddDays(-30));

        Assert.False(EncodeQualityStandings.IsDue(OnTheCard, [measured], Noon));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Measured, measured), EncodeQualityStandings.Of(OnTheCard, [measured], false, Noon));
    }

    [Fact(DisplayName = "a measured case that was asked for again is due, waits, and still shows the result it has")]
    public void AMeasuredCaseAskedForAgainIsDue()
    {
        EncodeQualityMeasurement measured = Measured(Noon.AddDays(-30));
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(OnTheCard, Noon.AddMinutes(-1));

        Assert.True(EncodeQualityStandings.IsDue(OnTheCard, [asked, measured], Noon));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Waiting, measured), EncodeQualityStandings.Of(OnTheCard, [asked, measured], false, Noon));
    }

    [Fact(DisplayName = "a failure is left alone for a day and is due again after it")]
    public void AFailureIsLeftAloneForADay()
    {
        EncodeQualityMeasurement failed = EncodeQualityMeasurement.Failed(OnTheCard, Noon, "the programme exited 1");
        DateTime justBefore = Noon.AddHours(24).AddSeconds(-1);
        DateTime aDayOn = Noon.AddHours(24);

        Assert.False(EncodeQualityStandings.IsDue(OnTheCard, [failed], justBefore));
        Assert.True(EncodeQualityStandings.IsDue(OnTheCard, [failed], aDayOn));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Failed, failed), EncodeQualityStandings.Of(OnTheCard, [failed], false, justBefore));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Waiting, failed), EncodeQualityStandings.Of(OnTheCard, [failed], false, aDayOn));
    }

    [Fact(DisplayName = "a failure asked about again is due at once")]
    public void AFailureAskedAboutAgainIsDueAtOnce()
    {
        EncodeQualityMeasurement failed = EncodeQualityMeasurement.Failed(OnTheCard, Noon.AddMinutes(-5), "the programme exited 1");
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(OnTheCard, Noon.AddMinutes(-1));

        Assert.True(EncodeQualityStandings.IsDue(OnTheCard, [asked, failed], Noon));
    }

    [Fact(DisplayName = "a machine that had no sample is looked at again every time, and stands as having none until it has")]
    public void AMachineThatHadNoSampleIsLookedAtAgain()
    {
        EncodeQualityMeasurement none = EncodeQualityMeasurement.NoSample(OnTheCard, Noon.AddMinutes(-1));

        Assert.True(EncodeQualityStandings.IsDue(OnTheCard, [none], Noon));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.NoSample, none), EncodeQualityStandings.Of(OnTheCard, [none], false, Noon));
    }

    [Fact(DisplayName = "while a measurement runs the case stands as measuring, beside the result it had before")]
    public void WhileAMeasurementRunsTheCaseStandsAsMeasuring()
    {
        EncodeQualityMeasurement measured = Measured(Noon.AddDays(-30));
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(OnTheCard, Noon.AddMinutes(-1));

        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Measuring, measured), EncodeQualityStandings.Of(OnTheCard, [asked, measured], true, Noon));
        Assert.Equal(new EncodeQualityStanding(EncodeQualityState.Measuring, null), EncodeQualityStandings.Of(OnTheCard, [], true, Noon));
    }

    [Fact(DisplayName = "the value in use is the newest one measured, whatever was asked or failed after it")]
    public void TheValueInUseIsTheNewestOneMeasured()
    {
        EncodeQualityMeasurement older = Measured(Noon.AddDays(-30), 22);
        EncodeQualityMeasurement newer = Measured(Noon.AddDays(-2), 24);
        EncodeQualityMeasurement failed = EncodeQualityMeasurement.Failed(OnTheCard, Noon.AddDays(-1), "the programme exited 1");
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(OnTheCard, Noon);

        Assert.Equal(24, EncodeQualityStandings.Quantiser([asked, failed, newer, older]));
        Assert.Null(EncodeQualityStandings.Quantiser([asked, failed]));
        Assert.Null(EncodeQualityStandings.Quantiser([]));
    }

    private static EncodeQualityMeasurement Measured(DateTime at, int quantiser = 24)
        => EncodeQualityMeasurement.Measured(OnTheCard, at, EncodeQualityMeasurementTests.Searched(quantiser, [-0.5, -0.5]));
}
