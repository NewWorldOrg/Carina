using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentLearningRoundTests
{
    private static readonly DateTime At = new(2026, 10, 19, 18, 30, 0, DateTimeKind.Utc);

    private static readonly DateOnly Day = new(2026, 10, 20);

    private static readonly LearningFigures Figures = new(new ThemeFigures(12, 3, 0.92), new ThemeFigures(4, 1, 1));

    [Theory(DisplayName = "BR-CD-004: a day of learning runs from three in the morning in Japan to three the next morning")]
    [InlineData("2026-10-18T18:00:00Z", "2026-10-19")]
    [InlineData("2026-10-18T17:59:59Z", "2026-10-18")]
    [InlineData("2026-10-19T14:59:59Z", "2026-10-19")]
    [InlineData("2026-10-19T15:00:00Z", "2026-10-19")]
    [InlineData("2026-10-19T17:59:59Z", "2026-10-19")]
    public void ADayRunsFromThreeInTheMorningInJapan(string at, string day)
    {
        DateTime moment = DateTime.Parse(at, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal);

        Assert.Equal(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture), SegmentLearningRound.DayOf(moment));
    }

    [Theory(DisplayName = "BR-CD-004: a round learns while no round has read the recordings, and otherwise only when something changed after the last one that did was taken")]
    [InlineData(null, null, true)]
    [InlineData(null, "2026-10-19T03:00:00Z", true)]
    [InlineData("2026-10-19T03:00:00Z", null, false)]
    [InlineData("2026-10-19T03:00:00Z", "2026-10-19T03:00:00Z", false)]
    [InlineData("2026-10-19T03:00:00Z", "2026-10-19T02:59:59Z", false)]
    [InlineData("2026-10-19T03:00:00Z", "2026-10-19T03:00:01Z", true)]
    public void ARoundLearnsOnlyFromSomethingNew(string? lastRead, string? lastChanged, bool news)
    {
        Assert.Equal(news, SegmentLearningRound.HasNews(Moment(lastRead), Moment(lastChanged)));
    }

    [Fact(DisplayName = "a round is taken in universal time, no earlier than the day it is for")]
    public void ARoundIsTakenNoEarlierThanItsDay()
    {
        DateTime at = new(2026, 10, 19, 18, 30, 0, DateTimeKind.Utc);
        SegmentLearningRound late = SegmentLearningRound.Rehydrate(new DateOnly(2026, 10, 18), at, SegmentTrainingOutcome.NothingNew);

        Assert.Equal((new DateOnly(2026, 10, 18), at), (late.Day, late.TakenAt));
        Assert.Throws<ArgumentException>(() => SegmentLearningRound.Rehydrate(new DateOnly(2026, 10, 21), at, SegmentTrainingOutcome.NothingNew));
        Assert.Throws<ArgumentException>(() => SegmentLearningRound.Rehydrate(new DateOnly(2026, 10, 18), DateTime.SpecifyKind(at, DateTimeKind.Local), SegmentTrainingOutcome.NothingNew));
    }

    [Theory(DisplayName = "BR-CD-004, BR-CD-029: a round is kept with how it ended, naming a version exactly when it made one and holding figures exactly when it tried what it learned")]
    [InlineData(SegmentTrainingOutcome.NothingNew, false, false)]
    [InlineData(SegmentTrainingOutcome.NothingToLearnFrom, false, false)]
    [InlineData(SegmentTrainingOutcome.NotYet, false, true)]
    [InlineData(SegmentTrainingOutcome.Adopted, true, true)]
    [InlineData(SegmentTrainingOutcome.Unchanged, false, true)]
    [InlineData(SegmentTrainingOutcome.WentBack, true, true)]
    [InlineData(SegmentTrainingOutcome.Failed, false, false)]
    public void ARoundIsKeptAsItEnded(SegmentTrainingOutcome outcome, bool madeAVersion, bool tried)
    {
        LearningFigures? figures = tried ? Figures : null;
        int? version = madeAVersion ? 3 : null;
        SegmentLearningRound round = SegmentLearningRound.Rehydrate(Day, At, outcome, version, figures);

        Assert.Equal((Day, At, outcome, version, figures), (round.Day, round.TakenAt, round.Outcome, round.Version, round.Figures));
        Assert.Throws<ArgumentException>(() => SegmentLearningRound.Rehydrate(Day, At, outcome, madeAVersion ? null : 3, figures));
        Assert.Throws<ArgumentException>(() => SegmentLearningRound.Rehydrate(Day, At, outcome, version, tried ? null : Figures));
    }

    [Fact(DisplayName = "BR-CD-004: a round that stopped partway is never kept, nor one that ended in no known way, nor one naming a version before the first")]
    public void ARoundIsNotKeptOtherwise()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentLearningRound.Rehydrate(Day, At, SegmentTrainingOutcome.Stopped));
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentLearningRound.Rehydrate(Day, At, (SegmentTrainingOutcome)9));
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentLearningRound.Rehydrate(Day, At, SegmentTrainingOutcome.Adopted, 0, Figures));
    }

    [Theory(DisplayName = "BR-CD-004: a round read the recordings unless there was nothing new, it failed or it stopped partway, and only one that stopped is not kept")]
    [InlineData(SegmentTrainingOutcome.NothingNew, false, true)]
    [InlineData(SegmentTrainingOutcome.NothingToLearnFrom, true, true)]
    [InlineData(SegmentTrainingOutcome.NotYet, true, true)]
    [InlineData(SegmentTrainingOutcome.Adopted, true, true)]
    [InlineData(SegmentTrainingOutcome.Unchanged, true, true)]
    [InlineData(SegmentTrainingOutcome.WentBack, true, true)]
    [InlineData(SegmentTrainingOutcome.Failed, false, true)]
    [InlineData(SegmentTrainingOutcome.Stopped, false, false)]
    public void ARoundReadTheRecordingsOrNot(SegmentTrainingOutcome outcome, bool read, bool kept)
        => Assert.Equal((read, kept), (SegmentLearningRound.IsRead(outcome), SegmentLearningRound.IsKept(outcome)));

    private static DateTime? Moment(string? at)
        => at is null ? null : DateTime.Parse(at, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal);
}
