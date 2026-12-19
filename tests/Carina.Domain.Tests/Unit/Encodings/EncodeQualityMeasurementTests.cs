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
        Assert.Equal(EncodeQualityMeasurement.BelowTheBaseline, measurement.Reason);
    }

    [Fact(DisplayName = "a search with trials left to make is no measurement yet")]
    public void ASearchWithTrialsLeftIsNoMeasurement()
        => Assert.Throws<ArgumentException>(() => EncodeQualityMeasurement.Measured(Measured, Noon, EncodeQualitySearch.Begin()));

    [Fact(DisplayName = "a measurement that failed says why and names no value")]
    public void AMeasurementThatFailedSaysWhy()
    {
        EncodeQualityMeasurement measurement = EncodeQualityMeasurement.Failed(Measured, Noon, "the programme exited 1");

        Assert.Equal(EncodeQualityOutcome.Failed, measurement.Outcome);
        Assert.Equal("the programme exited 1", measurement.Reason);
        Assert.Null(measurement.Quantiser);
        Assert.Empty(measurement.Deltas);
        Assert.Null(measurement.SizeRatio);
        Assert.Null(measurement.SecondsPerMinute);
    }

    [Fact(DisplayName = "a failure with nothing to say is refused, and a long one keeps its end")]
    public void AFailureSaysSomething()
    {
        Assert.ThrowsAny<ArgumentException>(() => EncodeQualityMeasurement.Failed(Measured, Noon, " "));

        EncodeQualityMeasurement measurement = EncodeQualityMeasurement.Failed(Measured, Noon, new string('a', 600) + "the end");

        Assert.Equal(EncodeQualityMeasurement.LongestReason, Assert.IsType<string>(measurement.Reason).Length);
        Assert.EndsWith("the end", measurement.Reason, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a reason never carries the path of a file")]
    public void AReasonNeverCarriesAPath()
    {
        EncodeQualityMeasurement measurement = EncodeQualityMeasurement.Failed(Measured, Noon, "/srv/recordings/a.ts: No such file");

        Assert.DoesNotContain("/srv/recordings", measurement.Reason, StringComparison.Ordinal);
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
            EncodeQualityMeasurementId.New(), Noon, Measured, EncodeQualityOutcome.Failed, "why", chosen));
        Assert.Throws<ArgumentException>(() => EncodeQualityMeasurement.Rehydrate(
            EncodeQualityMeasurementId.New(), Noon, Measured, EncodeQualityOutcome.Measured, null, null));
    }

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
