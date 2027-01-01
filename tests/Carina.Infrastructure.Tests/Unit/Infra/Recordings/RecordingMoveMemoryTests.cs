using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingMoveMemoryTests
{
    private static readonly DateTimeOffset Noon = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Rest = TimeSpan.FromMinutes(1);

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static readonly OutputRoot Attic = new("attic-b-11223344");

    private readonly RecordingMoveMemory memory = new();

    [Fact(DisplayName = "7.3 row 4: a row put back rests for what it was put back for, and only until its rest is over")]
    public void ARowPutBackRestsForWhatItWasPutBackFor()
    {
        RecordingMove row = Row(Shelf, Attic);

        memory.PutBack(row.RecordingId, MoveHold.Recording, Noon);

        Assert.Equal(MoveHold.Recording, memory.WhyItRests(row, Noon + Rest - TimeSpan.FromSeconds(1), Rest));
        Assert.Null(memory.WhyItRests(row, Noon + Rest, Rest));
        Assert.Null(memory.WhyItRests(Row(Shelf, Attic), Noon, Rest));
    }

    [Fact(DisplayName = "7.3 row 4: every row between two disks that turned a copy away rests, until one of their copies is taken, and a row of other disks does not")]
    public void TheRowsOfDisksThatTurnedACopyAwayRest()
    {
        RecordingMove turnedAway = Row(Shelf, Attic);

        memory.TurnedAway(turnedAway, MoveHold.Disk, Noon);

        Assert.Equal(MoveHold.Disk, memory.WhyItRests(Row(Shelf, Attic), Noon, Rest));
        Assert.Null(memory.WhyItRests(Row(Attic, Shelf), Noon, Rest));

        memory.TookACopy(turnedAway);

        Assert.Null(memory.WhyItRests(Row(Shelf, Attic), Noon, Rest));
    }

    private static RecordingMove Row(OutputRoot from, OutputRoot to)
        => RecordingMove.Asked(RecordingId.New(), from, to, 1_000, Noon.UtcDateTime);
}
