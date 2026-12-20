using Carina.Domain.Encodings;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeFallingBehindsTests
{
    private const int Cores = 4;

    private static readonly DateTime Noon = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    private static readonly EncodeQualityCase OnTheCard = new(
        "6.1",
        EncodeEncoder.Nvenc,
        EncodeCodec.H265,
        EncodeResolution.AsSource,
        Deinterlace.EveryField);

    [Fact(DisplayName = "settings never measured, with nothing finished and nothing waiting, are not falling behind")]
    public void SettingsNeverMeasuredWithNothingKnownAreNotFallingBehind()
        => Assert.Null(EncodeFallingBehinds.Of(null, Cores, EncodePace.Unknown));

    [Fact(DisplayName = "a minute that takes exactly a minute keeps up, and one that takes longer does not")]
    public void AMinuteThatTakesExactlyAMinuteKeepsUp()
    {
        Assert.Null(EncodeFallingBehinds.Of(Ran(60), Cores, EncodePace.Unknown));
        Assert.Equal(
            new EncodeFallingBehind(EncodeFallingBehindReason.SlowerThanRealTime, null),
            EncodeFallingBehinds.Of(Ran(60.01), Cores, EncodePace.Unknown));
    }

    [Fact(DisplayName = "a minute that takes less than a minute keeps up")]
    public void AMinuteThatTakesLessThanAMinuteKeepsUp()
        => Assert.Null(EncodeFallingBehinds.Of(Ran(9.5), Cores, EncodePace.Unknown));

    [Fact(DisplayName = "settings slower than the recording say so first, even with a backlog beside it")]
    public void SettingsSlowerThanTheRecordingSaySoFirst()
    {
        EncodePace pace = Paced(waitingHours: 100, finished: 3);

        Assert.Equal(
            new EncodeFallingBehind(EncodeFallingBehindReason.SlowerThanRealTime, null),
            EncodeFallingBehinds.Of(Ran(61), Cores, pace));
    }

    [Fact(DisplayName = "settings that are not measured are not judged slow, and a backlog is still judged")]
    public void SettingsNotMeasuredAreNotJudgedSlowButABacklogIsStillJudged()
        => Assert.Equal(
            EncodeFallingBehindReason.Backlog,
            EncodeFallingBehinds.Of(null, Cores, Paced(waitingHours: 50, finished: 3))?.Reason);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void FewerThanThreeFinishedJobsJudgeNoBacklog(int finished)
    {
        EncodePace pace = Paced(waitingHours: 1000, finished);

        Assert.Null(EncodeFallingBehinds.Backlog(pace));
        Assert.Null(EncodeFallingBehinds.Of(null, Cores, pace));
    }

    [Fact(DisplayName = "three finished jobs are enough to judge a backlog")]
    public void ThreeFinishedJobsAreEnoughToJudgeABacklog()
        => Assert.Equal(
            new EncodeFallingBehind(EncodeFallingBehindReason.Backlog, 50),
            EncodeFallingBehinds.Of(null, Cores, Paced(waitingHours: 50, finished: 3)));

    [Fact(DisplayName = "a backlog of exactly a day keeps up, and one over a day does not")]
    public void ABacklogOfExactlyADayKeepsUp()
    {
        Assert.Null(EncodeFallingBehinds.Of(null, Cores, Paced(waitingHours: 24, finished: 3)));

        EncodeFallingBehind? over = EncodeFallingBehinds.Of(null, Cores, Paced(waitingHours: 24.01, finished: 3));

        Assert.Equal(EncodeFallingBehindReason.Backlog, over?.Reason);
        Assert.Equal(24.01, over!.BacklogHours!.Value, 6);
    }

    [Fact(DisplayName = "nothing waiting is no backlog, however slowly the finished jobs went")]
    public void NothingWaitingIsNoBacklog()
    {
        EncodePace pace = new(
            [],
            [.. Enumerable.Range(0, 3).Select(_ => Finished(TimeSpan.FromMinutes(30), TimeSpan.FromHours(10)))]);

        Assert.Equal(0, EncodeFallingBehinds.Backlog(pace));
        Assert.Null(EncodeFallingBehinds.Of(null, Cores, pace));
    }

    [Fact(DisplayName = "the pace is the length finished over the time it took, all jobs together, and the waiting length is divided by it")]
    public void ThePaceIsTheLengthFinishedOverTheTimeItTookAllTogether()
    {
        EncodePace pace = new(
            [Waiting(TimeSpan.FromHours(10)), Waiting(TimeSpan.FromHours(20))],
            [
                Finished(TimeSpan.FromHours(1), TimeSpan.FromHours(1)),
                Finished(TimeSpan.FromHours(1), TimeSpan.FromHours(1)),
                Finished(TimeSpan.FromHours(4), TimeSpan.FromHours(1)),
            ]);

        Assert.Equal(15, EncodeFallingBehinds.Backlog(pace)!.Value, 6);
    }

    [Fact(DisplayName = "a finished job with no length or that took no time is not counted, nor among the three")]
    public void AFinishedJobWithNoLengthOrNoTimeIsNotCounted()
    {
        EncodePace twoCounted = new(
            [Waiting(TimeSpan.FromHours(100))],
            [
                Finished(TimeSpan.FromHours(1), TimeSpan.FromHours(1)),
                Finished(TimeSpan.FromHours(1), TimeSpan.FromHours(1)),
                Finished(TimeSpan.Zero, TimeSpan.FromHours(1)),
                Finished(TimeSpan.FromHours(1), TimeSpan.Zero),
            ]);
        EncodePace threeCounted = twoCounted with
        {
            Finished = [.. twoCounted.Finished, Finished(TimeSpan.FromHours(1), TimeSpan.FromHours(1))],
        };

        Assert.Null(EncodeFallingBehinds.Backlog(twoCounted));
        Assert.Equal(100, EncodeFallingBehinds.Backlog(threeCounted)!.Value, 6);
    }

    [Fact(DisplayName = "the finished jobs looked at are those of the last seven days")]
    public void TheFinishedJobsLookedAtAreThoseOfTheLastSevenDays()
        => Assert.Equal(Noon.AddDays(-7), EncodeFallingBehinds.FinishedSince(Noon));

    [Fact(DisplayName = "the speed is read from a measurement that settled, with the cores it ran on, and from nothing else")]
    public void TheSpeedIsReadFromAMeasurementThatSettled()
    {
        EncodeQualityMeasurement measured = EncodeQualityMeasurement.Measured(OnTheCard, Noon, SearchedEncodeQuality.Held(24, 75), Cores);
        EncodeQualityMeasurement failed = EncodeQualityMeasurement.Failed(OnTheCard, Noon, EncodeQualityReason.ProgrammeFailed);

        Assert.Equal(new EncodeMeasuredSpeed(75, Cores), EncodeFallingBehinds.Speed(new EncodeQualityStanding(EncodeQualityState.Measured, measured, null)));
        Assert.Equal(new EncodeMeasuredSpeed(75, Cores), EncodeFallingBehinds.Speed(new EncodeQualityStanding(EncodeQualityState.Measuring, measured, null)));
        Assert.Null(EncodeFallingBehinds.Speed(new EncodeQualityStanding(EncodeQualityState.Failed, failed, EncodeQualityReason.ProgrammeFailed)));
        Assert.Null(EncodeFallingBehinds.Speed(EncodeQualityStanding.NotMeasured));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    public void ASpeedMeasuredOnOtherCoresThanARunTakesNowIsNotJudged(int coresNow)
        => Assert.Null(EncodeFallingBehinds.Of(Ran(120), coresNow, EncodePace.Unknown));

    [Fact(DisplayName = "a speed measured before the cores were kept is not judged")]
    public void ASpeedMeasuredBeforeTheCoresWereKeptIsNotJudged()
        => Assert.Null(EncodeFallingBehinds.Of(new EncodeMeasuredSpeed(120, null), Cores, EncodePace.Unknown));

    [Fact(DisplayName = "a running job counts what is left of it, and one with no progress counts all of it")]
    public void ARunningJobCountsWhatIsLeftOfIt()
    {
        EncodePace pace = new(
            [
                new EncodeWaitingLength(EncodeJobId.New(), TimeSpan.FromHours(40), 0.75),
                new EncodeWaitingLength(EncodeJobId.New(), TimeSpan.FromHours(20)),
            ],
            [.. Enumerable.Range(0, 3).Select(_ => Finished(TimeSpan.FromHours(1), TimeSpan.FromHours(1)))]);

        Assert.Equal(30, EncodeFallingBehinds.Backlog(pace)!.Value, 6);
    }

    [Fact(DisplayName = "a backlog too long for a span of time is still judged, and answered in hours")]
    public void ABacklogTooLongForASpanOfTimeIsStillJudged()
    {
        EncodePace pace = new(
            [Waiting(TimeSpan.FromHours(1000))],
            [.. Enumerable.Range(0, 3).Select(_ => Finished(TimeSpan.FromMilliseconds(1), TimeSpan.FromDays(1000)))]);

        EncodeFallingBehind? behind = EncodeFallingBehinds.Of(null, Cores, pace);

        Assert.Equal(EncodeFallingBehindReason.Backlog, behind?.Reason);
        Assert.True(behind!.BacklogHours > TimeSpan.MaxValue.TotalHours);
    }

    private static EncodePace Paced(double waitingHours, int finished)
        => new(
            [Waiting(TimeSpan.FromHours(waitingHours))],
            [.. Enumerable.Range(0, finished).Select(_ => Finished(TimeSpan.FromHours(1), TimeSpan.FromHours(1)))]);

    private static EncodeMeasuredSpeed Ran(double secondsPerMinute) => new(secondsPerMinute, Cores);

    private static EncodeWaitingLength Waiting(TimeSpan length) => new(EncodeJobId.New(), length);

    private static EncodeFinishedPace Finished(TimeSpan length, TimeSpan took) => new(EncodeJobId.New(), length, took);
}
