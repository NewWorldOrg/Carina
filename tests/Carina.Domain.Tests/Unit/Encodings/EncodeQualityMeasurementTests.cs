using Carina.Domain.Encodings;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualityMeasurementTests
{
    private static readonly DateTime Noon = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    private static readonly EncodeQualityCase Measured = new(
        "6.1",
        EncodeEncoder.Nvenc,
        EncodeCodec.H265,
        EncodeResolution.AsSource,
        Deinterlace.EveryField);

    [Fact(DisplayName = "a measurement that chose a value keeps the value, how each sample stood, the size and the time, and what was measured")]
    public void AMeasurementThatChoseAValueKeepsIt()
    {
        EncodeQualityMeasurement measurement = EncodeQualityMeasurement.Measured(Measured, Noon, Searched(24, [-0.5, -0.4]));

        Assert.Equal(EncodeQualityOutcome.Measured, measurement.Outcome);
        Assert.Equal(24, measurement.Quantiser);
        Assert.Equal([0.2, -0.1], measurement.Deltas);
        Assert.Equal(0.6, measurement.SizeRatio);
        Assert.Equal(12, measurement.SecondsPerMinute);
        Assert.Equal(Measured, measurement.Case);
        Assert.Equal(Noon, measurement.MeasuredAt);
        Assert.Null(measurement.Reason);
    }

    [Fact(DisplayName = "a measurement that had to settle for the finest value says the baseline was not reached")]
    public void AMeasurementThatSettledForTheFinestValueSaysSo()
    {
        EncodeQualityMeasurement measurement = EncodeQualityMeasurement.Measured(Measured, Noon, Searched(null, [-0.6, -0.5]));

        Assert.Equal(EncodeQualitySearch.Finest, measurement.Quantiser);
        Assert.Equal(EncodeQualityReason.BelowTheBaseline, measurement.Reason);
    }

    [Fact(DisplayName = "a search with trials left to make is no measurement yet")]
    public void ASearchWithTrialsLeftIsNoMeasurement()
        => Assert.Throws<ArgumentException>(() => EncodeQualityMeasurement.Measured(Measured, Noon, EncodeQualitySearch.Begin()));

    [Fact(DisplayName = "a measurement that failed says why and names no value")]
    public void AMeasurementThatFailedSaysWhy()
    {
        EncodeQualityMeasurement measurement = EncodeQualityMeasurement.Failed(Measured, Noon, EncodeQualityReason.ProgrammeFailed);

        Assert.Equal(EncodeQualityOutcome.Failed, measurement.Outcome);
        Assert.Equal(EncodeQualityReason.ProgrammeFailed, measurement.Reason);
        Assert.Null(measurement.Quantiser);
        Assert.Empty(measurement.Deltas);
        Assert.Null(measurement.SizeRatio);
        Assert.Null(measurement.SecondsPerMinute);
    }

    [Theory(DisplayName = "a failure gives one of the reasons a failure has, a chosen value at most that it stayed below the baseline, and nothing else gives a reason")]
    [InlineData(EncodeQualityOutcome.Failed, EncodeQualityReason.ProgrammeFailed, true)]
    [InlineData(EncodeQualityOutcome.Failed, EncodeQualityReason.NothingMade, true)]
    [InlineData(EncodeQualityOutcome.Failed, EncodeQualityReason.NoReading, true)]
    [InlineData(EncodeQualityOutcome.Failed, EncodeQualityReason.NoWorkPlace, true)]
    [InlineData(EncodeQualityOutcome.Failed, EncodeQualityReason.BelowTheBaseline, false)]
    [InlineData(EncodeQualityOutcome.Failed, EncodeQualityReason.ProgrammeVersionUnread, false)]
    [InlineData(EncodeQualityOutcome.Failed, EncodeQualityReason.OutputRootNotHeld, false)]
    [InlineData(EncodeQualityOutcome.Failed, null, false)]
    [InlineData(EncodeQualityOutcome.Measured, null, true)]
    [InlineData(EncodeQualityOutcome.Measured, EncodeQualityReason.BelowTheBaseline, true)]
    [InlineData(EncodeQualityOutcome.Measured, EncodeQualityReason.ProgrammeFailed, false)]
    [InlineData(EncodeQualityOutcome.Asked, null, true)]
    [InlineData(EncodeQualityOutcome.Asked, EncodeQualityReason.ProgrammeFailed, false)]
    [InlineData(EncodeQualityOutcome.NoSample, null, true)]
    [InlineData(EncodeQualityOutcome.NoSample, EncodeQualityReason.OutputRootNotHeld, false)]
    public void AReasonFitsTheWayAMeasurementEnded(EncodeQualityOutcome outcome, EncodeQualityReason? reason, bool fits)
    {
        Assert.Equal(fits, EncodeQualityReasons.Fits(outcome, reason));

        EncodeQualityTrial? chosen = outcome is EncodeQualityOutcome.Measured ? new EncodeQualityTrial(24, [0, 0], 0.6, 12) : null;
        Func<EncodeQualityMeasurement> rehydrated = () => EncodeQualityMeasurement.Rehydrate(
            EncodeQualityMeasurementId.New(), Noon, Measured, outcome, reason, chosen);

        if (fits)
        {
            Assert.Equal(reason, rehydrated().Reason);

            return;
        }

        Assert.Throws<ArgumentException>(rehydrated);
    }

    [Fact(DisplayName = "a measurement keeps the revision of the arguments its case was measured with")]
    public void AMeasurementKeepsTheRevisionOfItsCase()
    {
        EncodeQualityCase second = Measured with { Revision = 2 };

        EncodeQualityMeasurement measurement = EncodeQualityMeasurement.Asked(second, Noon);

        Assert.Equal(2, measurement.Revision);
        Assert.Equal(second, measurement.Case);
        Assert.NotEqual(Measured, measurement.Case);
    }

    [Fact(DisplayName = "a machine with nothing to cut a sample from, and a measurement asked for again, name no value and no reason")]
    public void NoSampleAndAskedNameNothing()
    {
        EncodeQualityMeasurement none = EncodeQualityMeasurement.NoSample(Measured, Noon);
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(Measured, Noon);

        Assert.Equal((EncodeQualityOutcome.NoSample, null, null), (none.Outcome, none.Quantiser, none.Reason));
        Assert.Equal((EncodeQualityOutcome.Asked, null, null), (asked.Outcome, asked.Quantiser, asked.Reason));
    }

    [Fact(DisplayName = "a value is named by a measurement that chose one and by no other")]
    public void AValueIsNamedOnlyByAMeasurementThatChoseOne()
    {
        var chosen = new EncodeQualityTrial(24, [0, 0], 0.6, 12);

        Assert.Throws<ArgumentException>(() => EncodeQualityMeasurement.Rehydrate(
            EncodeQualityMeasurementId.New(), Noon, Measured, EncodeQualityOutcome.Failed, EncodeQualityReason.ProgrammeFailed, chosen));
        Assert.Throws<ArgumentException>(() => EncodeQualityMeasurement.Rehydrate(
            EncodeQualityMeasurementId.New(), Noon, Measured, EncodeQualityOutcome.Measured, null, null));
    }

    [Fact(DisplayName = "a measurement that chose a value keeps how many cores it ran on, and one written before the cores were kept says none")]
    public void AMeasurementKeepsTheCoresItRanOn()
    {
        EncodeQualitySearch search = Searched(24, [-0.6, -0.7]);

        Assert.Equal(4, EncodeQualityMeasurement.Measured(Measured, Noon, search, 4).Cores);
        Assert.Null(EncodeQualityMeasurement.Measured(Measured, Noon, search).Cores);
        Assert.Null(EncodeQualityMeasurement.Failed(Measured, Noon, EncodeQualityReason.ProgrammeFailed).Cores);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AMeasurementRanOnAtLeastOneCore(int cores)
        => Assert.Throws<ArgumentOutOfRangeException>(() => EncodeQualityMeasurement.Measured(Measured, Noon, Searched(24, [-0.6, -0.7]), cores));

    [Fact(DisplayName = "only a measurement that chose a value says how many cores it ran on")]
    public void OnlyAMeasurementThatChoseAValueSaysItsCores()
        => Assert.Throws<ArgumentException>(() => EncodeQualityMeasurement.Rehydrate(
            EncodeQualityMeasurementId.New(), Noon, Measured, EncodeQualityOutcome.Failed, EncodeQualityReason.ProgrammeFailed, null, 4));

    [Fact(DisplayName = "a measurement is timed in UTC")]
    public void AMeasurementIsTimedInUtc()
        => Assert.ThrowsAny<ArgumentException>(() => EncodeQualityMeasurement.Asked(Measured, DateTime.SpecifyKind(Noon, DateTimeKind.Local)));

    internal static EncodeQualitySearch Searched(int? coarsestThatHolds, double[] deltasWhenItFails)
    {
        EncodeQualitySearch search = EncodeQualitySearch.Begin();

        while (search.Next is { } quantiser)
        {
            double[] deltas = quantiser <= coarsestThatHolds ? [0.2, -0.1] : deltasWhenItFails;
            search = search.After(new EncodeQualityTrial(quantiser, deltas, 0.6, 12));
        }

        return search;
    }
}
