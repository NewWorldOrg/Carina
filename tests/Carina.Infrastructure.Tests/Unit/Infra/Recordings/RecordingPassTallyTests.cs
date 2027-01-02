using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingPassTallyTests
{
    private static readonly OutputRoot Bulk = new("bulk");

    private static readonly OutputRoot Spare = new("spare");

    [Fact(DisplayName = "a recording settled or left as it was is read, counted under how it was settled, and not taken a second time")]
    public void WhatWasTakenIsReadOnce()
    {
        RecordingPassTally<CaptionState> tally = new();
        RecordingId kept = RecordingId.New();
        RecordingId left = RecordingId.New();

        tally.Count(kept, RecordingWorked<CaptionState>.Settling(CaptionState.Ready));
        tally.Count(left, RecordingWorked<CaptionState>.LeftAsItWas);

        Assert.Equal((2, 1, 0, 0), (tally.Read, tally.TalliedAs(CaptionState.Ready), tally.TalliedAs(CaptionState.Failed), tally.DisksAway));
        Assert.False(tally.IsStillToTake(kept, Bulk));
        Assert.False(tally.IsStillToTake(left, Bulk));
        Assert.True(tally.IsStillToTake(RecordingId.New(), Bulk));
    }

    [Fact(DisplayName = "a recording that found its disk away is not read, and takes that disk and every recording on it out of the pass")]
    public void ADiskFoundAwayIsOutOfThePass()
    {
        RecordingPassTally<CaptionState> tally = new();

        tally.Count(RecordingId.New(), RecordingWorked<CaptionState>.FindingAway(Spare));
        tally.Count(RecordingId.New(), RecordingWorked<CaptionState>.FindingAway(Spare));

        Assert.Equal((0, 1), (tally.Read, tally.DisksAway));
        Assert.Equal([Bulk], tally.StillWithinReach([Bulk, Spare]));
        Assert.False(tally.IsStillToTake(RecordingId.New(), Spare));
        Assert.True(tally.IsStillToTake(RecordingId.New(), Bulk));
    }

    [Fact(DisplayName = "a pass that gives way counts what it leaves for the next time among what it read, settled under nothing")]
    public void GivingWayCountsWhatIsLeft()
    {
        RecordingPassTally<CaptionState> tally = new();
        tally.Count(RecordingId.New(), RecordingWorked<CaptionState>.Settling(CaptionState.Absent));

        tally.GiveWay(2);

        Assert.True(tally.GaveWay);
        Assert.Equal((3, 1), (tally.Read, tally.TalliedAs(CaptionState.Absent)));
        Assert.Throws<ArgumentOutOfRangeException>(() => tally.GiveWay(-1));
    }
}
