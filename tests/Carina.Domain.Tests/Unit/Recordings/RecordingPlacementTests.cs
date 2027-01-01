using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingPlacementTests
{
    private const long Gigabyte = 1_000_000_000L;

    private const long TerrestrialHour = 7_425_000_000L;

    private static readonly DateTime Noon = new(2026, 8, 26, 12, 0, 0, DateTimeKind.Utc);

    private static readonly OutputRoot Primary = new("primary");

    private static readonly OutputRoot A = new("disk-a-0000000a");

    private static readonly OutputRoot B = new("disk-b-0000000b");

    private static readonly OutputRoot C = new("disk-c-0000000c");

    [Fact(DisplayName = "the disk with the most room left once what its running recordings will still write is taken off is the one recorded on")]
    public void TheDiskWithTheMostRoomLeftAfterItsRunningRecordingsIsFirst()
    {
        RecordingPlacement placement = Place(
            InUse(A, B),
            Answered(Room(A, 900 * Gigabyte), Room(B, 890 * Gigabyte), Room(C, 950 * Gigabyte)),
            running: [Running(A, 60), Running(A, 90)]);

        Assert.Equal([B, A], Order(placement));
    }

    [Fact(DisplayName = "a disk that is not in use is not weighed however much room it has")]
    public void ADiskThatIsNotInUseIsNotWeighed()
    {
        RecordingPlacement placement = Place(
            InUse(A),
            Answered(Room(A, 10 * Gigabyte), Room(C, 950 * Gigabyte)));

        Assert.Equal([A], Order(placement));
    }

    [Fact(DisplayName = "of two disks with the same room left, the one with fewer recordings running comes first")]
    public void OfTwoDisksWithTheSameRoomLeftTheOneWithFewerRunningIsFirst()
    {
        RecordingPlacement placement = Place(
            InUse(A, B),
            Answered(Room(A, 500 * Gigabyte), Room(B, 500 * Gigabyte)),
            running: [Over(A)]);

        Assert.Equal([B, A], Order(placement));
    }

    [Fact(DisplayName = "of two disks with the same room left and as many recordings running, the one whose name sorts first comes first")]
    public void OfTwoDisksAlikeTheOneWhoseNameSortsFirstIsFirst()
    {
        RecordingPlacement placement = Place(
            InUse(B, A),
            Answered(Room(B, 500 * Gigabyte), Room(A, 500 * Gigabyte)));

        Assert.Equal([A, B], Order(placement));
    }

    [Fact(DisplayName = "the second of two recordings starting in one round goes to the other of two disks alike, because the first is counted as running")]
    public void TheSecondOfTwoStartsInOneRoundGoesToTheOtherDisk()
    {
        IReadOnlyList<StorageRootDto> answered = Answered(Room(A, 500 * Gigabyte), Room(B, 500 * Gigabyte));

        OutputRoot first = Place(InUse(A, B), answered).InOrder[0].Root;
        OutputRoot second = Place(InUse(A, B), answered, running: [Running(first, 60)]).InOrder[0].Root;

        Assert.Equal(A, first);
        Assert.Equal(B, second);
    }

    [Fact(DisplayName = "what a disk is weighed with is the programme and the recordings running on that disk alone")]
    public void ADiskIsWeighedWithTheRecordingsRunningOnItAlone()
    {
        RecordingPlacement placement = Place(
            InUse(A, B),
            Answered(Room(A, 900 * Gigabyte), Room(B, 890 * Gigabyte)),
            running: [Running(A, 60), Running(A, 60)]);

        PlacedDisk onB = placement.InOrder[0];
        PlacedDisk onA = placement.InOrder[1];

        Assert.Equal((Int128)TerrestrialHour, onB.Verdict.EstimatedBytes);
        Assert.Equal(1, onB.Verdict.Weighed);
        Assert.Equal(890 * Gigabyte, onB.Verdict.FreeBytes);
        Assert.Equal((Int128)(3 * TerrestrialHour), onA.Verdict.EstimatedBytes);
        Assert.Equal(3, onA.Verdict.Weighed);
    }

    [Fact(DisplayName = "on a machine with the one configured root, the placement is that root with the verdict the precheck gave before")]
    public void WithOneConfiguredRootThePlacementIsThatRootAsBefore()
    {
        IReadOnlyList<StorageRootDto> answered = Answered(Room(Primary, 3 * Gigabyte));

        RecordingPlacement placement = Place(DisksInUse.Of([], Primary), answered, running: [Running(Primary, 30)]);

        PlacedDisk only = Assert.Single(placement.InOrder);
        DiskPrecheckVerdict before = DiskPrecheck.Weigh(Primary, answered, Starting(), [Running(Primary, 30).Demand], Noon);

        Assert.Equal(Primary, only.Root);
        Assert.Equal(before, only.Verdict);
        Assert.Equal(DiskShortfall.ShortOfTheEstimate, only.Verdict.Shortfall);
        Assert.Null(placement.FixedPassedOver);
    }

    [Fact(DisplayName = "a disk in use that the answer does not name, cannot measure or cannot write to goes after every disk that can be used")]
    public void ADiskThatCannotBeUsedGoesAfterEveryDiskThatCan()
    {
        OutputRoot unseen = new("disk-0-unseen");
        OutputRoot unmeasured = new("disk-1-unmeasured");
        OutputRoot readOnly = new("disk-2-readonly");

        RecordingPlacement placement = Place(
            InUse(unseen, unmeasured, readOnly, B),
            Answered(
                Room(unmeasured, 0, total: 0),
                Room(readOnly, 900 * Gigabyte, writable: false),
                Room(B, 1 * Gigabyte)));

        Assert.Equal(B, placement.InOrder[0].Root);
        Assert.Equal(DiskShortfall.RootUndeclared, Verdict(placement, unseen).Shortfall);
        Assert.Equal(DiskShortfall.RootUnmeasured, Verdict(placement, unmeasured).Shortfall);
        Assert.Equal(DiskShortfall.RootNotWritable, Verdict(placement, readOnly).Shortfall);
    }

    [Fact(DisplayName = "disks that cannot be used are ordered by the room they had when last measured, and those never measured come last by name")]
    public void DisksThatCannotBeUsedAreOrderedByTheirLastMeasurement()
    {
        OutputRoot never = new("disk-0-never");
        OutputRoot alsoNever = new("disk-1-never");

        RecordingPlacement placement = Place(
            InUse(alsoNever, never, A, B),
            Answered(Room(A, 0, total: 0), Room(B, 0, total: 0)),
            lastMeasured: [Room(A, 100 * Gigabyte), Room(B, 300 * Gigabyte)],
            running: [Running(B, 60)]);

        Assert.Equal([B, A, never, alsoNever], Order(placement));
    }

    [Fact(DisplayName = "when every disk in use is unmeasured, the one that had the least room is not the one started on just because its name sorts first")]
    public void WhenEveryDiskIsUnmeasuredTheLastMeasurementChooses()
    {
        RecordingPlacement placement = Place(
            InUse(A, B),
            Answered(Room(A, 0, total: 0), Room(B, 0, total: 0)),
            lastMeasured: [Room(A, 2 * Gigabyte), Room(B, 700 * Gigabyte)]);

        Assert.Equal([B, A], Order(placement));
    }

    [Fact(DisplayName = "when the driver gives no answer, the disks are chosen by what was last measured of each")]
    public void WhenTheDriverGivesNoAnswerTheLastMeasurementChooses()
    {
        RecordingPlacement placement = Place(
            InUse(A, B),
            answered: null,
            lastMeasured: [Room(A, 2 * Gigabyte), Room(B, 700 * Gigabyte)]);

        Assert.Equal([B, A], Order(placement));
        Assert.All(placement.InOrder, placed => Assert.Equal(DiskShortfall.RootsUnknown, placed.Verdict.Shortfall));
    }

    [Fact(DisplayName = "when the driver has never answered, the configured root comes first and the rest follow by name")]
    public void WhenTheDriverHasNeverAnsweredTheConfiguredRootIsFirst()
    {
        RecordingPlacement placement = Place(
            DisksInUse.Of([Row(B), Row(A)], Primary),
            answered: null);

        Assert.Equal([Primary, A, B], Order(placement));
    }

    [Fact(DisplayName = "when the driver has never answered and the configured root is switched off, the disks in use go by name")]
    public void WhenTheDriverHasNeverAnsweredAndTheConfiguredRootIsOffTheDisksGoByName()
    {
        RecordingPlacement placement = Place(
            DisksInUse.Of([Row(B), Row(A), Row(Primary, inUse: false)], Primary),
            answered: null);

        Assert.Equal([A, B], Order(placement));
    }

    [Fact(DisplayName = "with no disk in use there is nowhere to record")]
    public void WithNoDiskInUseThereIsNowhereToRecord()
    {
        RecordingPlacement placement = Place(
            DisksInUse.Of([Row(Primary, inUse: false)], Primary),
            Answered(Room(Primary, 900 * Gigabyte)));

        Assert.Empty(placement.InOrder);
        Assert.False(placement.EveryDiskIsMeasuredAndShort);
    }

    [Fact(DisplayName = "a fixed disk that can be used and has room for the programme is recorded on though another has more room")]
    public void AFixedDiskWithRoomForTheProgrammeIsFirst()
    {
        RecordingPlacement placement = Place(
            Fixed(A, B),
            Answered(Room(A, TerrestrialHour), Room(B, 900 * Gigabyte)));

        Assert.Equal([A, B], Order(placement));
        Assert.Equal(A, placement.Fixed);
        Assert.Null(placement.FixedPassedOver);
        Assert.Null(placement.WhyNotOnTheFixedDisk(A, null));
    }

    [Fact(DisplayName = "room for the programme on the fixed disk is what is left after the recordings running there")]
    public void RoomOnTheFixedDiskIsWhatIsLeftAfterItsRunningRecordings()
    {
        RecordingPlacement placement = Place(
            Fixed(A, B),
            Answered(Room(A, 2 * TerrestrialHour - 1), Room(B, 900 * Gigabyte)),
            running: [Running(A, 60)]);

        Assert.Equal([B, A], Order(placement));
        Assert.Equal(DiskPassedOver.ShortOfRoom, placement.FixedPassedOver);
    }

    public static TheoryData<long, long, bool, DiskPassedOver> FixedDisksThatCannotBeUsed => new()
    {
        { 0, 0, true, DiskPassedOver.Unmeasured },
        { 900 * Gigabyte, 1_000 * Gigabyte, false, DiskPassedOver.NotWritable },
        { TerrestrialHour - 1, 1_000 * Gigabyte, true, DiskPassedOver.ShortOfRoom },
    };

    [Theory(DisplayName = "a fixed disk that cannot be measured, cannot be written to or has no room for the programme is passed over for the one chosen without it, and the reason is kept")]
    [MemberData(nameof(FixedDisksThatCannotBeUsed))]
    public void AFixedDiskThatCannotTakeTheProgrammeIsPassedOver(long free, long total, bool writable, DiskPassedOver because)
    {
        RecordingPlacement placement = Place(
            Fixed(A, B),
            Answered(Room(A, free, total, writable), Room(B, 100 * Gigabyte)));

        Assert.Equal([B, A], Order(placement));
        Assert.Equal(because, placement.FixedPassedOver);

        Assert.Equal(because, placement.WhyNotOnTheFixedDisk(B, null));
    }

    [Theory(DisplayName = "5.2: what the row keeps about the fixed disk is the fault that says why it was not used, at the time given, with no words of its own")]
    [InlineData(DiskPassedOver.NotFound, RecordingFault.FixedDiskNotFound)]
    [InlineData(DiskPassedOver.Unmeasured, RecordingFault.FixedDiskUnmeasured)]
    [InlineData(DiskPassedOver.NotWritable, RecordingFault.FixedDiskNotWritable)]
    [InlineData(DiskPassedOver.ShortOfRoom, RecordingFault.FixedDiskShortOfRoom)]
    [InlineData(DiskPassedOver.StartUnanswered, RecordingFault.FixedDiskStartUnanswered)]
    public void WhatTheRowKeepsAboutTheFixedDiskIsTheFaultThatSaysWhy(DiskPassedOver because, RecordingFault kept)
    {
        OutcomeDetail noted = RecordingPlacement.KeptOffTheFixedDisk(because, Noon);

        Assert.Equal(kept, noted.Fault);
        Assert.Null(noted.TuneFailure);
        Assert.Equal(string.Empty, noted.Note);
        Assert.Equal(Noon, noted.NoticedAt);
    }

    [Fact(DisplayName = "a fixed disk the answer does not name is passed over as not found")]
    public void AFixedDiskTheAnswerDoesNotNameIsPassedOverAsNotFound()
    {
        RecordingPlacement placement = Place(Fixed(A, B), Answered(Room(B, 100 * Gigabyte)));

        Assert.Equal([B, A], Order(placement));
        Assert.Equal(DiskPassedOver.NotFound, placement.FixedPassedOver);
    }

    [Fact(DisplayName = "a fixed disk is passed over as unmeasured while the driver gives no answer and another disk was last seen with more room")]
    public void AFixedDiskIsPassedOverAsUnmeasuredWhileTheDriverGivesNoAnswer()
    {
        RecordingPlacement placement = Place(
            Fixed(A, B),
            answered: null,
            lastMeasured: [Room(A, 1 * Gigabyte), Room(B, 100 * Gigabyte)]);

        Assert.Equal([B, A], Order(placement));
        Assert.Equal(DiskPassedOver.Unmeasured, placement.FixedPassedOver);
    }

    [Fact(DisplayName = "a fixed disk too small for the programme is still recorded on when it is the only disk in use, and nothing says it was passed over")]
    public void AFixedDiskTooSmallIsStillUsedWhenItIsTheOnlyOne()
    {
        RecordingPlacement placement = Place(Fixed(A), Answered(Room(A, 1 * Gigabyte)));

        PlacedDisk only = Assert.Single(placement.InOrder);

        Assert.Equal(A, only.Root);
        Assert.Equal(DiskShortfall.ShortOfTheEstimate, only.Verdict.Shortfall);
        Assert.Null(placement.FixedPassedOver);
        Assert.Null(placement.WhyNotOnTheFixedDisk(A, null));
    }

    [Fact(DisplayName = "a fixed disk too small for the programme is still recorded on when the other disks have less room left")]
    public void AFixedDiskTooSmallIsStillUsedWhenTheOthersHaveLess()
    {
        RecordingPlacement placement = Place(
            Fixed(B, A),
            Answered(Room(A, 1 * Gigabyte), Room(B, 2 * Gigabyte)));

        Assert.Equal([B, A], Order(placement));
        Assert.Null(placement.FixedPassedOver);
    }

    [Fact(DisplayName = "a disk the driver refused lately goes last though it has the most room")]
    public void ADiskRefusedLatelyGoesLast()
    {
        RecordingPlacement placement = Place(
            InUse(A, B, C),
            Answered(Room(A, 900 * Gigabyte), Room(B, 500 * Gigabyte), Room(C, 100 * Gigabyte)),
            setAside: [new DiskSetAside(A, DiskPassedOver.NotWritable)]);

        Assert.Equal([B, C, A], Order(placement));
    }

    [Fact(DisplayName = "when every disk was refused lately they are tried in the order they would have had")]
    public void WhenEveryDiskWasRefusedLatelyTheOrderIsAsItWouldHaveBeen()
    {
        RecordingPlacement placement = Place(
            InUse(A, B),
            Answered(Room(A, 900 * Gigabyte), Room(B, 500 * Gigabyte)),
            setAside: [new DiskSetAside(B, DiskPassedOver.NotWritable), new DiskSetAside(A, DiskPassedOver.NotFound)]);

        Assert.Equal([A, B], Order(placement));
    }

    [Fact(DisplayName = "a fixed disk the driver refused lately goes last with the reason the driver gave")]
    public void AFixedDiskRefusedLatelyGoesLastWithTheReasonTheDriverGave()
    {
        RecordingPlacement placement = Place(
            Fixed(A, B),
            Answered(Room(A, 900 * Gigabyte), Room(B, 500 * Gigabyte)),
            setAside: [new DiskSetAside(A, DiskPassedOver.NotFound)]);

        Assert.Equal([B, A], Order(placement));
        Assert.Equal(DiskPassedOver.NotFound, placement.FixedPassedOver);
    }

    [Fact(DisplayName = "a recording that started on another disk because the driver refused the fixed one just now says so with the reason of that refusal")]
    public void ARefusalJustNowIsTheReasonTheFixedDiskWasNotUsed()
    {
        RecordingPlacement placement = Place(
            Fixed(A, B),
            Answered(Room(A, 900 * Gigabyte), Room(B, 500 * Gigabyte)));

        Assert.Equal(DiskPassedOver.NotWritable, placement.WhyNotOnTheFixedDisk(B, DiskPassedOver.NotWritable));
    }

    [Fact(DisplayName = "a recording that ended up on the fixed disk after another was refused says nothing about the fixed disk")]
    public void ARecordingThatEndedUpOnTheFixedDiskSaysNothing()
    {
        RecordingPlacement placement = Place(
            Fixed(A, B),
            Answered(Room(A, 1 * Gigabyte), Room(B, 500 * Gigabyte)));

        Assert.Equal(DiskPassedOver.ShortOfRoom, placement.FixedPassedOver);
        Assert.Null(placement.WhyNotOnTheFixedDisk(A, null));
    }

    [Fact(DisplayName = "with nothing fixed, nothing is said about a fixed disk wherever the recording started")]
    public void WithNothingFixedNothingIsSaidAboutAFixedDisk()
    {
        RecordingPlacement placement = Place(InUse(A, B), Answered(Room(A, 1 * Gigabyte), Room(B, 500 * Gigabyte)));

        Assert.Null(placement.Fixed);
        Assert.Null(placement.WhyNotOnTheFixedDisk(A, DiskPassedOver.NotWritable));
    }

    [Fact(DisplayName = "every disk in use is measured and short only when each was measured and has no room for what it would hold")]
    public void EveryDiskIsShortOnlyWhenEachWasMeasuredAndHasNoRoom()
    {
        Assert.True(Place(InUse(A, B), Answered(Room(A, 1 * Gigabyte), Room(B, 0))).EveryDiskIsMeasuredAndShort);
        Assert.False(Place(InUse(A, B), Answered(Room(A, 1 * Gigabyte), Room(B, 500 * Gigabyte))).EveryDiskIsMeasuredAndShort);
    }

    public static TheoryData<long, long, bool> DisksNotKnownToBeShort => new()
    {
        { 0, 0, true },
        { 900 * Gigabyte, 1_000 * Gigabyte, false },
    };

    [Theory(DisplayName = "one disk that could not be measured or written to is enough for the disks not to count as all short")]
    [MemberData(nameof(DisksNotKnownToBeShort))]
    public void ADiskThatCouldNotBeMeasuredOrWrittenToIsNotKnownToBeShort(long free, long total, bool writable)
        => Assert.False(
            Place(InUse(A, B), Answered(Room(A, 1 * Gigabyte), Room(B, free, total, writable))).EveryDiskIsMeasuredAndShort);

    [Fact(DisplayName = "a disk the answer does not name, or an answer that never came, does not count as every disk being short")]
    public void AnUnseenDiskOrNoAnswerIsNotEveryDiskBeingShort()
    {
        Assert.False(Place(InUse(A, B), Answered(Room(A, 1 * Gigabyte))).EveryDiskIsMeasuredAndShort);
        Assert.False(Place(InUse(A), answered: null).EveryDiskIsMeasuredAndShort);
    }

    [Fact(DisplayName = "a disk this process does not see is not recorded on while another disk in use has room for the programme, however much more room it has")]
    public void ADiskOutOfSightIsNotRecordedOnWhileAnotherHasRoom()
    {
        RecordingPlacement placement = Place(
            InUse(A, B, C),
            Answered(Room(A, 900 * Gigabyte), Room(B, TerrestrialHour), Room(C, 2 * TerrestrialHour)),
            hidden: [A]);

        Assert.Equal([C, B, A], Order(placement));
        Assert.True(Verdict(placement, A).HasRoom);
    }

    [Fact(DisplayName = "a disk this process does not see but with room for the programme goes before a seen disk that would lose the end of it, and before a disk that cannot be used")]
    public void ADiskOutOfSightWithRoomGoesBeforeASeenDiskThatIsTooSmall()
    {
        RecordingPlacement placement = Place(
            InUse(A, B, C),
            Answered(Room(A, 900 * Gigabyte), Room(B, TerrestrialHour - 1), Room(C, 0, total: 0)),
            lastMeasured: [Room(C, 2_000 * Gigabyte)],
            hidden: [A]);

        Assert.Equal([A, B, C], Order(placement));
    }

    [Fact(DisplayName = "when this process sees no disk in use, a recording is still started, on the one with the most room left")]
    public void WhenEveryDiskIsOutOfSightTheOneWithTheMostRoomIsRecordedOn()
    {
        RecordingPlacement placement = Place(
            InUse(A, B),
            Answered(Room(A, 300 * Gigabyte), Room(B, 900 * Gigabyte)),
            hidden: [A, B]);

        Assert.Equal([B, A], Order(placement));
    }

    [Fact(DisplayName = "when the driver gives no answer, a disk this process does not see goes after every seen disk that was measured before")]
    public void WithNoAnswerADiskOutOfSightGoesAfterTheSeenOnesMeasuredBefore()
    {
        RecordingPlacement placement = Place(
            InUse(A, B, C),
            answered: null,
            lastMeasured: [Room(A, 900 * Gigabyte), Room(B, 2 * Gigabyte)],
            hidden: [A]);

        Assert.Equal([B, A, C], Order(placement));
    }

    [Fact(DisplayName = "a fixed disk this process does not see is passed over as not found though it has room for the programme")]
    public void AFixedDiskOutOfSightIsPassedOverAsNotFound()
    {
        RecordingPlacement placement = Place(
            Fixed(A, B),
            Answered(Room(A, 900 * Gigabyte), Room(B, TerrestrialHour)),
            hidden: [A]);

        Assert.Equal([B, A], Order(placement));
        Assert.Equal(DiskPassedOver.NotFound, placement.FixedPassedOver);
        Assert.Equal(DiskPassedOver.NotFound, placement.WhyNotOnTheFixedDisk(B, null));
    }

    [Fact(DisplayName = "a fixed disk this process does not see is still recorded on when it is the only disk in use, and nothing says it was passed over")]
    public void AFixedDiskOutOfSightIsStillUsedWhenItIsTheOnlyOne()
    {
        RecordingPlacement placement = Place(Fixed(A), Answered(Room(A, 900 * Gigabyte)), hidden: [A]);

        Assert.Equal([A], Order(placement));
        Assert.Null(placement.FixedPassedOver);
    }

    private static RecordingPlacement Place(
        DisksInUse disks,
        IReadOnlyList<StorageRootDto>? answered,
        IReadOnlyList<StorageRootDto>? lastMeasured = null,
        IReadOnlyList<RootDemand>? running = null,
        IReadOnlyList<DiskSetAside>? setAside = null,
        IReadOnlyList<OutputRoot>? hidden = null)
        => RecordingPlacement.Of(
            disks,
            new DiskReadings(
                answered,
                lastMeasured ?? [],
                (hidden ?? []).Select(FolderOf).ToHashSet(StringComparer.Ordinal)),
            running ?? [],
            Starting(),
            Noon,
            setAside ?? []);

    private static OutputRoot[] Order(RecordingPlacement placement) => [.. placement.InOrder.Select(placed => placed.Root)];

    private static DiskPrecheckVerdict Verdict(RecordingPlacement placement, OutputRoot root)
        => placement.InOrder.Single(placed => placed.Root.Equals(root)).Verdict;

    private static DisksInUse InUse(params OutputRoot[] roots)
        => DisksInUse.Of([.. roots.Select(root => Row(root)), Row(Primary, inUse: false)], Primary);

    private static DisksInUse Fixed(OutputRoot pinned, params OutputRoot[] others)
        => DisksInUse.Of(
            [Row(pinned, isFixed: true), .. others.Select(root => Row(root)), Row(Primary, inUse: false)],
            Primary);

    private static RecordingDisk Row(OutputRoot root, bool inUse = true, bool isFixed = false)
        => RecordingDisk.Rehydrate(root, null, inUse, isFixed, Noon.AddDays(-1));

    private static IReadOnlyList<StorageRootDto> Answered(params StorageRootDto[] roots) => roots;

    private static StorageRootDto Room(OutputRoot root, long free, long total = 4_000 * Gigabyte, bool writable = true)
        => new()
        {
            Name = root.Value,
            Folder = root.Equals(Primary) ? null : FolderOf(root),
            FreeBytes = free,
            TotalBytes = total,
            Writable = writable,
        };

    private static string FolderOf(OutputRoot root) => $"folder-of-{root.Value}";

    private static RecordingDemand Starting() => new(TunerKind.Terrestrial, Noon, Noon.AddHours(1));

    private static RootDemand Running(OutputRoot root, int minutesLeft)
        => new(root, RecordingDemand.AtTheHeaviestRate(Noon.AddMinutes(-10), Noon.AddMinutes(minutesLeft)));

    private static RootDemand Over(OutputRoot root)
        => new(root, RecordingDemand.AtTheHeaviestRate(Noon.AddHours(-2), Noon.AddHours(-1)));
}
