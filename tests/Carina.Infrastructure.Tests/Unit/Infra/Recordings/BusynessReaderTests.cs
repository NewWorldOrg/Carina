using Carina.Domain.Captions;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class BusynessReaderTests
{
    private static readonly DateTime Closed = RecordingMatrix.Ended;

    private readonly ShelvedRecordings recordings = new();

    [Fact(DisplayName = "a programme being recorded makes this machine busy until its session has had time to wind up")]
    public async Task AProgrammeBeingRecordedMakesThisMachineBusy()
    {
        recordings.Rows.Add(RecordingMatrix.Started(RecordingMatrix.Bulk, 4001));

        Assert.True((await ReadAsync(Closed.AddMinutes(-10))).Recording);
        Assert.True((await ReadAsync(Closed)).Recording);
    }

    [Fact(DisplayName = "a recording that is over and only waits for its file to be weighed, on a disk this process does not see, leaves this machine idle, so captions, data broadcasts, segments, learning and the measuring of encodes go on for the other disks")]
    public async Task ARecordingThatOnlyWaitsToBeWeighedLeavesThisMachineIdle()
    {
        Recording unweighed = RecordingMatrix.Started(RecordingMatrix.Bulk, 4001);
        recordings.Rows.Add(unweighed);
        DateTime later = Closed.AddMinutes(10);

        Busyness read = await ReadAsync(later);

        Assert.True(unweighed.IsInFlight);
        Assert.False(read.Recording);
        Assert.Equal(IdleVerdict.Idle, Idleness.Judge(read, later));
    }

    private Task<Busyness> ReadAsync(DateTime at)
        => new BusynessReader(recordings, new NoReservations(), new NobodyWatching()).ReadAsync(at, CancellationToken.None);

    private sealed class NobodyWatching : IWatching
    {
        public bool Anyone => false;
    }
}
