using Carina.Domain.Encodings;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualityDomainServiceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTimeOffset Noon = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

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

    private readonly HeldEncodeQualityMeasurements measurements = new();

    private readonly HandTurnedClock clock = new(Noon);

    private EncodeQualityDomainService Service => new(measurements, clock);

    [Fact(DisplayName = "asking for a measured case to be measured again writes the asking down once, and the case is due")]
    public async Task AskingWritesTheAskingDownOnce()
    {
        measurements.Measurements.Add(Measured(Noon.UtcDateTime.AddDays(-3)));

        EncodeQualityAsking first = await Service.AskAsync(OnTheCard, Cancel);
        EncodeQualityAsking second = await Service.AskAsync(OnTheCard, Cancel);

        Assert.Equal(EncodeQualityAsking.Asked, first);
        Assert.Equal(EncodeQualityAsking.AlreadyAsked, second);
        Assert.Single(measurements.Measurements, each => each.Outcome is EncodeQualityOutcome.Asked && each.MeasuredAt == Noon.UtcDateTime);
        Assert.True(await Service.IsDueAsync(OnTheCard, Cancel));
        Assert.Equal(EncodeQualityState.Waiting, (await Service.ReadAsync(OnTheCard, false, true, Cancel)).State);
    }

    [Fact(DisplayName = "a case never measured is due already, so asking writes nothing")]
    public async Task ACaseNeverMeasuredIsDueAlready()
    {
        EncodeQualityAsking asking = await Service.AskAsync(OnTheCard, Cancel);

        Assert.Equal(EncodeQualityAsking.AlreadyAsked, asking);
        Assert.Empty(measurements.Measurements);
        Assert.True(await Service.IsDueAsync(OnTheCard, Cancel));
    }

    [Fact(DisplayName = "there is nothing to measure for what the processor encodes or where nothing can encode")]
    public async Task ThereIsNothingToMeasureOnTheProcessor()
    {
        Assert.Equal(EncodeQualityAsking.NothingToMeasure, await Service.AskAsync(OnTheProcessor, Cancel));
        Assert.Equal(EncodeQualityAsking.NothingToMeasure, await Service.AskAsync(null, Cancel));
        Assert.False(await Service.IsDueAsync(OnTheProcessor, Cancel));
        Assert.False(await Service.IsDueAsync(null, Cancel));
        Assert.Equal(EncodeQualityStanding.NotMeasured, await Service.ReadAsync(OnTheProcessor, false, true, Cancel));
        Assert.Empty(measurements.Measurements);
    }

    [Fact(DisplayName = "a failure a day old is due again by the clock handed in")]
    public async Task AFailureADayOldIsDueAgain()
    {
        measurements.Measurements.Add(EncodeQualityMeasurement.Failed(OnTheCard, Noon.UtcDateTime, EncodeQualityReason.ProgrammeFailed));

        bool atOnce = await Service.IsDueAsync(OnTheCard, Cancel);
        clock.Turn(TimeSpan.FromHours(24));
        bool aDayOn = await Service.IsDueAsync(OnTheCard, Cancel);

        Assert.False(atOnce);
        Assert.True(aDayOn);
    }

    [Fact(DisplayName = "a result is read for its own case only")]
    public async Task AResultIsReadForItsOwnCaseOnly()
    {
        measurements.Measurements.Add(Measured(Noon.UtcDateTime.AddDays(-3)));
        var another = new EncodeQualityCase("7.0", EncodeEncoder.Nvenc, EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField);

        Assert.Equal(EncodeQualityState.Measured, (await Service.ReadAsync(OnTheCard, false, true, Cancel)).State);
        Assert.Equal(EncodeQualityState.Waiting, (await Service.ReadAsync(another, false, true, Cancel)).State);
    }

    [Fact(DisplayName = "whether the newest word on a case is that there was no sample can be asked")]
    public async Task WhetherTheNewestWordIsNoSampleCanBeAsked()
    {
        bool before = await Service.SaysNoSampleAsync(OnTheCard, Cancel);
        measurements.Measurements.Add(EncodeQualityMeasurement.NoSample(OnTheCard, Noon.UtcDateTime));
        bool after = await Service.SaysNoSampleAsync(OnTheCard, Cancel);

        Assert.False(before);
        Assert.True(after);
    }

    private static EncodeQualityMeasurement Measured(DateTime at)
        => EncodeQualityMeasurement.Measured(OnTheCard, at, EncodeQualityMeasurementTests.Searched(24, [-0.5, -0.5]));
}
