using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Integrity;

using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualityRoomTests : IDisposable
{
    private static readonly OutputRoot Encodes = new("encodes");

    private static readonly OutputRoot Spare = new("spare");

    private readonly TempTree shelf = new();

    private readonly TempTree spare = new();

    private readonly TempTree workshop = new();

    public void Dispose()
    {
        shelf.Dispose();
        spare.Dispose();
        workshop.Dispose();
    }

    [Fact(DisplayName = "a measurement works where the jobs of the same root work: beside the artefacts, or in the workshop when one is set")]
    public void AMeasurementWorksWhereTheJobsWork()
    {
        Assert.Equal(shelf.Root, Room().Of(Encodes));
        Assert.Equal(workshop.Root, Room(workshop.Root).Of(Encodes));
        Assert.Null(Room().Of(new OutputRoot("unheld")));
    }

    [Fact(DisplayName = "a file is placed in the room under the measurement's own name for that part and sample")]
    public void AFileIsPlacedUnderTheMeasurementsOwnName()
        => Assert.Equal(
            Path.Combine(shelf.Root, "quality.baseline2.measuring"),
            EncodeQualityRoom.Place(shelf.Root, EncodeMeasuringPart.Baseline, 2));

    [Fact(DisplayName = "a sweep removes what measurements left in every room this process works in, by name and without looking at what else lies there")]
    public void ASweepRemovesWhatMeasurementsLeftAndNothingElse()
    {
        string left = EncodeFileName.Measuring(EncodeMeasuringPart.Sample, 1).Value;
        string alsoLeft = EncodeFileName.Measuring(EncodeMeasuringPart.Trial, 2).Value;
        shelf.Holding(left, 10).Holding("recording.profile.mp4", 10).Holding("a.b.attempt1.encoding", 10).Holding("quality.mp4", 10);
        shelf.Holding("quality.sample3.measuring", 10);
        spare.Holding(alsoLeft, 10);
        shelf.Holding($"deeper/{left}", 10);

        int removed = Room().Sweep();

        Assert.Equal(2, removed);
        Assert.False(File.Exists(shelf.Under(left)));
        Assert.False(File.Exists(spare.Under(alsoLeft)));
        Assert.True(File.Exists(shelf.Under("recording.profile.mp4")));
        Assert.True(File.Exists(shelf.Under("a.b.attempt1.encoding")));
        Assert.True(File.Exists(shelf.Under("quality.mp4")));
        Assert.True(File.Exists(shelf.Under("quality.sample3.measuring")));
        Assert.True(File.Exists(shelf.Under("deeper", left)));
    }

    [Fact(DisplayName = "with a workshop set, the sweep looks there and leaves the shelves alone")]
    public void WithAWorkshopTheSweepLooksThere()
    {
        string left = EncodeFileName.Measuring(EncodeMeasuringPart.Sample, 1).Value;
        workshop.Holding(left, 10);
        shelf.Holding(left, 10);

        int removed = Room(workshop.Root).Sweep();

        Assert.Equal(1, removed);
        Assert.False(File.Exists(workshop.Under(left)));
        Assert.True(File.Exists(shelf.Under(left)));
    }

    [Fact(DisplayName = "a room that is not there is swept as holding nothing")]
    public void ARoomThatIsNotThereIsSweptAsHoldingNothing()
        => Assert.Equal(0, Room(Path.Combine(workshop.Root, "gone")).Sweep());

    [Fact(DisplayName = "a file that was made is weighed and then discarded, and one never made weighs nothing")]
    public void AFileIsWeighedAndDiscarded()
    {
        shelf.Holding("made", 123);
        EncodeQualityRoom room = Room();

        long weighed = room.Weigh(shelf.Under("made"));
        room.Discard(shelf.Under("made"));

        Assert.Equal(123, weighed);
        Assert.False(File.Exists(shelf.Under("made")));
        Assert.Equal(0, room.Weigh(shelf.Under("never")));
    }

    private EncodeQualityRoom Room(string? workedIn = null)
        => new(
            new EncodePlaces(
                new OutputRootMounts(new IntegritySettings()),
                new EncodeSettings
                {
                    OutputRoots = [new StorageRootPath(Encodes, shelf.Root), new StorageRootPath(Spare, spare.Root)],
                    WorkedIn = workedIn,
                }),
            NullLogger<EncodeQualityRoom>.Instance);
}
