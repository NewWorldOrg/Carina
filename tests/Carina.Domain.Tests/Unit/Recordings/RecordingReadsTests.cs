using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingReadsTests
{
    private static readonly RecordingId Recording = new(Guid.Parse("0a1b2c3d-0000-4000-8000-000000000001"));

    private static readonly RecordingId Another = new(Guid.Parse("0a1b2c3d-0000-4000-8000-000000000002"));

    private static readonly OutputRoot Primary = new("primary");

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private readonly RecordingReads reads = new();

    [Fact(DisplayName = "a recording is being read from the moment its path is asked for until the reader lets go")]
    public void ARecordingIsBeingReadUntilTheReaderLetsGo()
    {
        Assert.False(reads.IsBeingRead(Recording));

        RecordingRead reading = reads.Begin(Recording, Primary);

        Assert.True(reads.IsBeingRead(Recording));
        Assert.False(reads.IsBeingRead(Another));

        reading.Dispose();

        Assert.False(reads.IsBeingRead(Recording));
    }

    [Fact(DisplayName = "a recording two readers hold is being read until both let go, and letting go twice counts once")]
    public void ARecordingTwoReadersHoldIsReadUntilBothLetGo()
    {
        RecordingRead first = reads.Begin(Recording, Primary);
        RecordingRead second = reads.Begin(Recording, Primary);

        first.Dispose();
        first.Dispose();

        Assert.True(reads.IsBeingRead(Recording));

        second.Dispose();

        Assert.False(reads.IsBeingRead(Recording));
    }

    [Fact(DisplayName = "until a recording is moved, a reader is sent to the disk its row named")]
    public void UntilARecordingIsMovedAReaderIsSentWhereItsRowSaid()
    {
        using RecordingRead reading = reads.Begin(Recording, Primary);

        Assert.Equal(Primary, reading.Root);
        Assert.Equal(Primary, reads.Now(Recording, Primary));
    }

    [Fact(DisplayName = "once a recording is moved, a reader that still names the disk it left is sent to the disk it is on")]
    public void OnceMovedAReaderNamingTheOldDiskIsSentToTheNewOne()
    {
        reads.Moved(Recording, Primary, Shelf);

        using RecordingRead stale = reads.Begin(Recording, Primary);
        using RecordingRead fresh = reads.Begin(Recording, Shelf);
        using RecordingRead other = reads.Begin(Another, Primary);

        Assert.Equal([Shelf, Shelf, Primary], [stale.Root, fresh.Root, other.Root]);
        Assert.Equal(Shelf, reads.Now(Recording, Primary));
    }

    [Fact(DisplayName = "a recording put back on the disk it left sends a reader that names the other disk back there")]
    public void ARecordingPutBackSendsAReaderBack()
    {
        reads.Moved(Recording, Primary, Shelf);
        reads.Moved(Recording, Shelf, Primary);

        Assert.Equal(Primary, reads.Now(Recording, Shelf));
        Assert.Equal(Primary, reads.Now(Recording, Primary));
    }
}
