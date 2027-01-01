using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;

using Puppis.Contracts;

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

    [Fact(DisplayName = "7.4: an old file its disk would not let go of is remembered until the driver answers otherwise, the row moves on or the row is gone")]
    public void AnOldFileThatStaysIsRememberedUntilSomethingElseIsHeard()
    {
        RecordingMove row = Row(Shelf, Attic);
        SourceReading kept = new(SourceStanding.Later, SessionRefusalTitles.FileLeftBehind);

        memory.HeardOfTheOldFile(row.RecordingId, kept);
        memory.KeepOnly([row]);
        Assert.True(memory.TheOldFileStays(row.RecordingId));
        Assert.False(memory.TheOldFileStays(RecordingId.New()));

        memory.HeardOfTheOldFile(row.RecordingId, new SourceReading(SourceStanding.Later, null));
        Assert.False(memory.TheOldFileStays(row.RecordingId));

        memory.HeardOfTheOldFile(row.RecordingId, kept);
        memory.MovedOn(row.RecordingId);
        Assert.False(memory.TheOldFileStays(row.RecordingId));

        memory.HeardOfTheOldFile(row.RecordingId, kept);
        memory.KeepOnly([]);
        Assert.False(memory.TheOldFileStays(row.RecordingId));
    }

    [Fact(DisplayName = "7.3 rows 7 and 8: how long a row has been without either disk is counted from when that was first seen, and starts over once a disk was found, the driver answered about the file, the row moved on or the row is gone")]
    public void HowLongARowIsWithoutEitherDiskStartsOverOnceADiskWasFound()
    {
        RecordingMove row = Row(Shelf, Attic);
        RecordingId id = row.RecordingId;
        Action[] startingOver =
        [
            () => memory.FoundADisk(id),
            () => memory.HeardOfTheOldFile(id, new SourceReading(SourceStanding.Later, SessionRefusalTitles.RecordingInProgress)),
            () => memory.MovedOn(id),
            () => memory.KeepOnly([]),
        ];

        foreach (Action startOver in startingOver)
        {
            Assert.Equal(TimeSpan.Zero, memory.WithoutEitherDiskFor(id, Noon));
            memory.HeardOfTheOldFile(id, new SourceReading(SourceStanding.DiskAway, SessionRefusalTitles.OutputUnavailable));
            memory.KeepOnly([row]);
            Assert.Equal(Rest, memory.WithoutEitherDiskFor(id, Noon + Rest));

            startOver();
        }

        Assert.Equal(TimeSpan.Zero, memory.WithoutEitherDiskFor(id, Noon + Rest));
    }

    private static RecordingMove Row(OutputRoot from, OutputRoot to)
        => RecordingMove.Asked(RecordingId.New(), from, to, 1_000, Noon.UtcDateTime);
}
