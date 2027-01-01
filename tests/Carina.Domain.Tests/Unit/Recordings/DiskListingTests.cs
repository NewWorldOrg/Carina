using System.Text.Json;

using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class DiskListingTests
{
    private static readonly DateTime Noon = new(2026, 9, 2, 12, 0, 0, DateTimeKind.Utc);

    private static readonly OutputRoot Primary = new("primary");

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static readonly OutputRoot Attic = new("attic-b-11223344");

    private static readonly ReservedDiskNames Taken = new(
        [Primary],
        [new OutputRoot("encoded"), new OutputRoot("thumbnails"), new OutputRoot("captions")]);

    private static readonly StorageRootDto[] AllThree =
    [
        Room("primary", 40, 100),
        Room(Shelf.Value, 70, 200, folder: "shelf-a"),
        Room(Attic.Value, 90, 200, folder: "attic"),
    ];

    private static readonly DiskSights Nothing = new(
        [],
        new ConfiguredRoots(Primary, []),
        [],
        [],
        new HashSet<string>(StringComparer.Ordinal),
        [],
        [],
        MoveSurroundings.Clear,
        ReservedDiskNames.None);

    [Fact(DisplayName = "10: a machine with the configured root alone lists that one disk, in use and ready to record, with what is free on it")]
    public void AMachineWithTheConfiguredRootAloneListsThatOneDisk()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with { Storage = [Room("primary", 40, 100)] });

        Assert.Equal([new DiskLine(Primary, null, true, DiskState.InUse, null, 40, 100, 0, 0, 0, null)], lines);
    }

    [Fact(DisplayName = "9.3: a disk the driver found and somebody switched on is listed by its name and its folder, after the configured roots")]
    public void AFoundDiskSwitchedOnIsListedByItsNameAndFolder()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Rows = [Row(Shelf, "shelf-a", inUse: true)],
            Storage = [Room("bulk", 10, 20), Room("primary", 40, 100), Room(Shelf.Value, 70, 200, folder: "shelf-a")],
            Found = [Disk("shelf-a", 70, 200, Shelf.Value)],
            FoldersTheAppSees = Seen("shelf-a"),
        });

        Assert.Equal(
            [
                ("primary", null, true, DiskState.InUse, null),
                ("bulk", null, false, DiskState.NotInUse, null),
                (Shelf.Value, "shelf-a", true, DiskState.InUse, null),
            ],
            lines.Select(Standing));
        Assert.Equal((70L, 200L), (lines[2].FreeBytes, lines[2].TotalBytes));
    }

    [Fact(DisplayName = "9.3: a disk the driver found and nobody marked is listed by its folder alone, switched off")]
    public void ADiskNobodyMarkedIsListedByItsFolderAlone()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Storage = [Room("primary", 40, 100)],
            Found = [Disk("shelf-a", 70, 200)],
            FoldersTheAppSees = Seen("shelf-a"),
        });

        Assert.Equal((null, "shelf-a", false, DiskState.NotInUse, null), Standing(lines[1]));
    }

    [Theory(DisplayName = "9.3: a disk that is switched off says why it cannot be switched on, in the driver's word for it")]
    [InlineData(DiskProblems.NoRoomLeft, DiskReason.NoRoomLeft)]
    [InlineData(DiskProblems.NotWritable, DiskReason.NotWritable)]
    [InlineData(DiskProblems.Unmeasured, DiskReason.Unmeasured)]
    [InlineData(DiskProblems.SharesADisk, DiskReason.SharesADisk)]
    [InlineData(DiskProblems.InsideAnotherPlace, DiskReason.InsideAnotherPlace)]
    [InlineData(DiskProblems.NameUsedTwice, DiskReason.NameUsedTwice)]
    [InlineData(DiskProblems.FolderTaken, DiskReason.FolderTaken)]
    [InlineData(DiskProblems.FilesUpTo4GB, DiskReason.FilesUpTo4GB)]
    [InlineData("aWordOfALaterDriver", DiskReason.Other)]
    public void ADiskSwitchedOffSaysWhyItCannotBeSwitchedOn(string problem, DiskReason reason)
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Found = [Disk("shelf-a", 0, 200, problem: problem)],
            FoldersTheAppSees = Seen("shelf-a"),
        });

        Assert.Equal((null, "shelf-a", false, DiskState.NotInUse, reason), Standing(lines[^1]));
    }

    [Fact(DisplayName = "9.2: every word the driver has for a disk it cannot use is one of the reasons the list gives")]
    public void EveryWordTheDriverHasIsAReasonOfItsOwn()
        => Assert.DoesNotContain(DiskReason.Other, DiskProblems.All.Select(DiskListing.ReasonOf).OfType<DiskReason>());

    [Fact(DisplayName = "9.3: each reason is spelled on the wire exactly as the driver's word for it, so a screen reads one vocabulary")]
    public void EachReasonIsSpelledAsTheDriversWord()
        => Assert.Equal(
            DiskProblems.All,
            DiskProblems.All.Select(word => JsonNamingPolicy.CamelCase.ConvertName(DiskListing.ReasonOf(word)!.Value.ToString())));

    [Fact(DisplayName = "9.3: a disk whose folder this process cannot see says so, unless the driver already says why it cannot be used")]
    public void ADiskThisProcessCannotSeeSaysSo()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Found = [Disk("shelf-a", 70, 200), Disk("shelf-b", 0, 0, problem: DiskProblems.Unmeasured)],
        });

        Assert.Equal(
            [DiskReason.HiddenFromTheApp, DiskReason.Unmeasured],
            lines.Skip(1).Select(line => line.Reason));
    }

    [Theory(DisplayName = "10: a disk that is switched on and full, read-only or unanswering cannot be written, and says which")]
    [InlineData(DiskProblems.NoRoomLeft, DiskReason.NoRoomLeft)]
    [InlineData(DiskProblems.NotWritable, DiskReason.NotWritable)]
    [InlineData(DiskProblems.Unmeasured, DiskReason.Unmeasured)]
    public void ADiskSwitchedOnThatCannotBeWrittenSaysWhich(string problem, DiskReason reason)
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Rows = [Row(Shelf, "shelf-a", inUse: true)],
            Found = [Disk("shelf-a", 0, 200, Shelf.Value, problem)],
            FoldersTheAppSees = Seen("shelf-a"),
        });

        Assert.Equal((Shelf.Value, "shelf-a", true, DiskState.NotWritable, reason), Standing(lines[^1]));
    }

    [Theory(DisplayName = "10: a configured root that is switched on and unmeasured, full or read-only cannot be written, and says which")]
    [InlineData(0, 0, true, DiskReason.Unmeasured)]
    [InlineData(0, 100, true, DiskReason.NoRoomLeft)]
    [InlineData(40, 100, false, DiskReason.NotWritable)]
    public void AConfiguredRootThatCannotBeWrittenSaysWhich(long free, long total, bool writable, DiskReason reason)
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with { Storage = [Room("primary", free, total, writable)] });

        Assert.Equal(("primary", null, true, DiskState.NotWritable, reason), Standing(Assert.Single(lines)));
    }

    [Fact(DisplayName = "9.3: a disk switched on that this process cannot see still records, and says it cannot be seen")]
    public void ADiskSwitchedOnThatCannotBeSeenStillRecords()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Rows = [Row(Shelf, "shelf-a", inUse: true)],
            Found = [Disk("shelf-a", 70, 200, Shelf.Value)],
        });

        Assert.Equal((Shelf.Value, "shelf-a", true, DiskState.InUse, DiskReason.HiddenFromTheApp), Standing(lines[^1]));
    }

    [Fact(DisplayName = "10: a disk that is switched on and in none of the driver's answers is missing, under the folder it was last seen in")]
    public void ADiskSwitchedOnAndInNoAnswerIsMissing()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Rows = [Row(new OutputRoot("bulk"), null, inUse: true), Row(Shelf, "shelf-a", inUse: true)],
            Storage = [Room("primary", 40, 100)],
            Tallies = [new DiskTally(Shelf, 4, 900, 0)],
        });

        Assert.Equal(
            [("bulk", null, true, DiskState.Missing, null), (Shelf.Value, "shelf-a", true, DiskState.Missing, null)],
            lines.Skip(1).Select(Standing));
        Assert.Equal((4, 900L), (lines[2].Recordings, lines[2].RecordingBytes));
    }

    [Fact(DisplayName = "9.3: a disk that is away and was never switched on is not listed, and the configured root that is away is")]
    public void ADiskThatIsAwayAndNotInUseIsNotListed()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with { Rows = [Row(Shelf, "shelf-a", inUse: false)] });

        Assert.Equal([("primary", null, true, DiskState.Missing, null)], lines.Select(Standing));
    }

    [Theory(DisplayName = "9.3: a disk that is away and switched off stays listed as missing while an unfinished move leaves it or goes to it, under the folder it was last seen in, and a finished move keeps nothing listed")]
    [InlineData(RecordingMoveStep.Waiting, true)]
    [InlineData(RecordingMoveStep.Copying, true)]
    [InlineData(RecordingMoveStep.Switched, true)]
    [InlineData(RecordingMoveStep.Done, false)]
    public void ADiskAwayIsListedWhileAMoveNeedsIt(RecordingMoveStep step, bool listed)
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Rows = [Row(Shelf, "shelf-a", inUse: false)],
            Storage = [Room("primary", 40, 100)],
            Tallies = [new DiskTally(Shelf, 4, 900, 0)],
            Moves = [Move(Shelf, Attic, step)],
        });

        Assert.Equal(
            listed
                ?
                [
                    ("primary", null, true, DiskState.InUse, null),
                    (Shelf.Value, "shelf-a", false, DiskState.Missing, null),
                    (Attic.Value, null, false, DiskState.Missing, null),
                ]
                : [("primary", null, true, DiskState.InUse, null)],
            lines.Select(Standing));
        Assert.Equal(listed ? [0, 4, 0] : [0], lines.Select(line => line.Recordings));
    }

    [Fact(DisplayName = "9.3: the configured root that is away and switched off is listed first and as missing while a move needs it, and not at all otherwise")]
    public void TheConfiguredRootThatIsAwayIsListedWhileAMoveNeedsIt()
    {
        DiskSights needed = Nothing with
        {
            Rows = [RecordingDisk.Configured(Primary, inUse: false, Noon), Row(Shelf, "shelf-a", inUse: true)],
            Found = [Disk("shelf-a", 70, 200, Shelf.Value)],
            FoldersTheAppSees = Seen("shelf-a"),
            Moves = [Move(Primary, Shelf, RecordingMoveStep.Switched)],
        };

        Assert.Equal(
            [("primary", null, false, DiskState.Missing, null), (Shelf.Value, "shelf-a", true, DiskState.InUse, null)],
            DiskListing.Of(needed).Select(Standing));
        Assert.Equal(
            [(Shelf.Value, "shelf-a", true, DiskState.InUse, null)],
            DiskListing.Of(needed with { Moves = [] }).Select(Standing));
    }

    [Fact(DisplayName = "9.3: a disk that is away and switched off stays listed as missing, with its move ended, while a recording could not be moved off it; the disk that recording was to go to is not listed for it, and the line goes once the failure is forgotten")]
    public void ADiskAwayIsListedWhileAFailureLeavesIt()
    {
        DiskSights failed = Nothing with
        {
            Rows = [Row(Shelf, "shelf-a", inUse: false), Row(Attic, "attic", inUse: false)],
            Storage = [Room("primary", 40, 100)],
            Tallies = [new DiskTally(Shelf, 4, 900, 0)],
            Moves = [Move(Shelf, Attic, RecordingMoveStep.Done), Move(Shelf, Attic, RecordingMoveStep.Failed)],
        };

        IReadOnlyList<DiskLine> lines = DiskListing.Of(failed);

        Assert.Equal(
            [("primary", null, true, DiskState.InUse, null), (Shelf.Value, "shelf-a", false, DiskState.Missing, null)],
            lines.Select(Standing));
        Assert.Equal((4, 900L), (lines[1].Recordings, lines[1].RecordingBytes));
        Assert.Equal(new DiskMoveSummary(Attic, 2, 1, 1, DiskMoveState.Ended), lines[1].Move);
        Assert.Equal(lines[1], DiskListing.LineOf(Shelf, failed));
        Assert.Equal(
            [("primary", null, true, DiskState.InUse, null)],
            DiskListing.Of(failed with { Moves = [] }).Select(Standing));
    }

    [Fact(DisplayName = "9.3: the configured root that is away and switched off is listed first and as missing while a recording could not be moved off it, and not for a recording that could not be moved to it")]
    public void TheConfiguredRootThatIsAwayIsListedWhileAFailureLeavesIt()
    {
        DiskSights failed = Nothing with
        {
            Rows = [RecordingDisk.Configured(Primary, inUse: false, Noon), Row(Shelf, "shelf-a", inUse: true)],
            Found = [Disk("shelf-a", 70, 200, Shelf.Value)],
            FoldersTheAppSees = Seen("shelf-a"),
            Moves = [Move(Primary, Shelf, RecordingMoveStep.Failed)],
        };

        IReadOnlyList<DiskLine> lines = DiskListing.Of(failed);

        Assert.Equal(
            [("primary", null, false, DiskState.Missing, null), (Shelf.Value, "shelf-a", true, DiskState.InUse, null)],
            lines.Select(Standing));
        Assert.Equal(DiskMoveState.Ended, lines[0].Move?.State);
        Assert.Equal(
            [(Shelf.Value, "shelf-a", true, DiskState.InUse, null)],
            DiskListing.Of(failed with { Moves = [Move(Shelf, Primary, RecordingMoveStep.Failed)] }).Select(Standing));
    }

    [Fact(DisplayName = "9.3: a disk that is there stays one line, switched off and not missing, while a recording could not be moved off it")]
    public void ADiskThatIsThereIsNotMissingForAFailure()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Rows = [Row(Shelf, "shelf-a", inUse: false)],
            Storage = [Room("primary", 40, 100)],
            Found = [Disk("shelf-a", 70, 200, Shelf.Value)],
            FoldersTheAppSees = Seen("shelf-a"),
            Moves = [Move(Shelf, Primary, RecordingMoveStep.Failed)],
        });

        Assert.Equal(
            [("primary", null, true, DiskState.InUse, null), (Shelf.Value, "shelf-a", false, DiskState.NotInUse, null)],
            lines.Select(Standing));
    }

    [Fact(DisplayName = "9.3: a disk that is there, or is listed as missing because it is in use, is one line and not two while a move needs it")]
    public void ADiskListedAlreadyIsNotListedTwice()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Rows = [Row(Shelf, "shelf-a", inUse: false), Row(Attic, "attic", inUse: true)],
            Storage = [Room("primary", 40, 100)],
            Found = [Disk("shelf-a", 70, 200, Shelf.Value)],
            FoldersTheAppSees = Seen("shelf-a"),
            Moves = [Move(Shelf, Attic, RecordingMoveStep.Waiting), Move(Primary, Attic, RecordingMoveStep.Waiting)],
        });

        Assert.Equal(
            [
                ("primary", null, true, DiskState.InUse, null),
                (Shelf.Value, "shelf-a", false, DiskState.NotInUse, null),
                (Attic.Value, "attic", true, DiskState.Missing, null),
            ],
            lines.Select(Standing));
    }

    [Fact(DisplayName = "4.5: the configured root somebody switched off is listed as not in use")]
    public void TheConfiguredRootSwitchedOffIsListedAsNotInUse()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Rows = [RecordingDisk.Configured(Primary, inUse: false, Noon), Row(Shelf, "shelf-a", inUse: true)],
            Storage = [Room("primary", 40, 100)],
            Found = [Disk("shelf-a", 70, 200, Shelf.Value)],
            FoldersTheAppSees = Seen("shelf-a"),
        });

        Assert.Equal(
            [("primary", null, false, DiskState.NotInUse, null), (Shelf.Value, "shelf-a", true, DiskState.InUse, null)],
            lines.Select(Standing));
    }

    [Fact(DisplayName = "9.3: a disk whose name the driver could not read is one line with the row of its folder, not a missing disk beside a nameless one")]
    public void ADiskWhoseNameCouldNotBeReadIsOneLineWithItsRow()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Rows = [Row(Shelf, "shelf-a", inUse: true)],
            Storage = [Room("primary", 40, 100)],
            Found = [Disk("shelf-a", 0, 0, problem: DiskProblems.Unmeasured)],
            FoldersTheAppSees = Seen("shelf-a"),
        });

        Assert.Equal(
            [
                ("primary", null, true, DiskState.InUse, null),
                (Shelf.Value, "shelf-a", true, DiskState.NotWritable, DiskReason.Unmeasured),
            ],
            lines.Select(Standing));
    }

    [Fact(DisplayName = "9.2: two disks carrying the same mark are two lines, neither of which can be switched on, and the row of that name is the one in its folder")]
    public void TwoDisksCarryingTheSameMarkAreTwoLines()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Rows = [Row(Shelf, "shelf-a", inUse: true)],
            Storage = [Room("primary", 40, 100)],
            Found =
            [
                Disk("shelf-a", 70, 200, Shelf.Value, DiskProblems.NameUsedTwice),
                Disk("shelf-copy", 70, 200, Shelf.Value, DiskProblems.NameUsedTwice),
            ],
            FoldersTheAppSees = Seen("shelf-a", "shelf-copy"),
        });

        Assert.Equal(
            [
                (Shelf.Value, "shelf-a", true, DiskState.NotWritable, DiskReason.NameUsedTwice),
                (null, "shelf-copy", false, DiskState.NotInUse, DiskReason.NameUsedTwice),
            ],
            lines.Skip(1).Select(Standing));
    }

    [Theory(DisplayName = "9.3: a found disk whose mark carries a name this process already uses is listed by its folder alone, switched off, and says the name is taken")]
    [InlineData("primary")]
    [InlineData("encoded")]
    [InlineData("thumbnails")]
    [InlineData("Captions")]
    public void AFoundDiskUnderANameThisProcessUsesSaysTheNameIsTaken(string marked)
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Storage = [Room("primary", 40, 100)],
            Found = [Disk("shelf-a", 70, 200, marked)],
            FoldersTheAppSees = Seen("shelf-a"),
            Reserved = Taken,
        });

        Assert.Equal(
            [
                ("primary", null, true, DiskState.InUse, null),
                (null, "shelf-a", false, DiskState.NotInUse, DiskReason.NameReserved),
            ],
            lines.Select(Standing));
    }

    [Fact(DisplayName = "9.3: a row written earlier under a name this process uses for another place is neither the line of its disk nor a missing disk")]
    public void ARowUnderAnotherPlacesNameIsNoLine()
    {
        OutputRoot encoded = new("encoded");
        DiskSights sights = Nothing with
        {
            Rows = [Row(encoded, "shelf-a", inUse: true), Row(new OutputRoot("thumbnails"), null, inUse: true)],
            Storage = [Room("primary", 40, 100)],
            Found = [Disk("shelf-a", 70, 200, encoded.Value)],
            FoldersTheAppSees = Seen("shelf-a"),
            Tallies = [new DiskTally(encoded, 4, 900, 1)],
            Reserved = Taken,
        };

        Assert.Equal(
            [
                ("primary", null, true, DiskState.InUse, null),
                (null, "shelf-a", false, DiskState.NotInUse, DiskReason.NameReserved),
            ],
            DiskListing.Of(sights).Select(Standing));
        Assert.Equal(0, DiskListing.Of(sights)[^1].Recordings);
    }

    [Fact(DisplayName = "9.3: a disk in use whose mark now carries a name this process uses stays the line of its row, and cannot be written")]
    public void ADiskInUseRemarkedWithATakenNameStaysTheLineOfItsRow()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Rows = [Row(Shelf, "shelf-a", inUse: true)],
            Storage = [Room("primary", 40, 100)],
            Found = [Disk("shelf-a", 70, 200, "thumbnails")],
            FoldersTheAppSees = Seen("shelf-a"),
            Reserved = Taken,
        });

        Assert.Equal(
            [(Shelf.Value, "shelf-a", true, DiskState.NotWritable, DiskReason.NameReserved)],
            lines.Skip(1).Select(Standing));
    }

    [Fact(DisplayName = "9.3: what the driver says is wrong with a disk is told before the taken name, and the taken name before the folder this process cannot see")]
    public void TheDriversWordComesBeforeTheTakenName()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Found =
            [
                Disk("shelf-a", 0, 0, "thumbnails", DiskProblems.Unmeasured),
                Disk("shelf-b", 70, 200, "thumbnails"),
            ],
            Reserved = Taken,
        });

        Assert.Equal([DiskReason.Unmeasured, DiskReason.NameReserved], lines.Skip(1).Select(line => line.Reason));
    }

    [Fact(DisplayName = "9.3: the recordings pointing at a disk are told with it, those still being written apart")]
    public void TheRecordingsOnADiskAreToldWithIt()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Storage = [Room("primary", 40, 100)],
            Tallies = [new DiskTally(Primary, 22, 96_000, 1), new DiskTally(Shelf, 3, 10, 0)],
        });

        DiskLine line = Assert.Single(lines);

        Assert.Equal((22, 96_000L, 1), (line.Recordings, line.RecordingBytes, line.RecordingsInFlight));
    }

    [Fact(DisplayName = "9.3: a disk being emptied says where to, how many recordings were asked, how many are done and that it is moving")]
    public void ADiskBeingEmptiedSaysHowFarItIs()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Storage = AllThree,
            Moves =
            [
                Move(Primary, Shelf, RecordingMoveStep.Done),
                Move(Primary, Shelf, RecordingMoveStep.Copying),
                Move(Primary, Shelf, RecordingMoveStep.Waiting),
                Move(Attic, Shelf, RecordingMoveStep.Waiting),
            ],
        });

        Assert.Equal(new DiskMoveSummary(Shelf, 3, 1, 0, DiskMoveState.Moving), lines[0].Move);
    }

    [Theory(DisplayName = "7.4: while a recording is about to start, or is written to either disk, the move says which of the two it waits for")]
    [InlineData(true, null, DiskMoveState.WaitingForAStart)]
    [InlineData(false, "primary", DiskMoveState.WaitingForRecording)]
    [InlineData(false, "shelf-a-0a1b2c3d", DiskMoveState.WaitingForRecording)]
    public void WhileARecordingIsNearTheMoveWaits(bool startIsNear, string? writtenTo, DiskMoveState state)
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Storage = AllThree,
            Moves = [Move(Primary, Shelf, RecordingMoveStep.Waiting)],
            Around = new MoveSurroundings(
                startIsNear,
                writtenTo is null ? new HashSet<OutputRoot>() : new HashSet<OutputRoot> { new(writtenTo) }),
        });

        Assert.Equal(state, lines[0].Move?.State);
    }

    [Theory(DisplayName = "9.3: a move that cannot go on says the one thing it waits for")]
    [InlineData(MoveHold.Disk, DiskMoveState.WaitingForDisk)]
    [InlineData(MoveHold.Use, DiskMoveState.WaitingForUse)]
    [InlineData(MoveHold.LedgerCheck, DiskMoveState.WaitingForCheck)]
    [InlineData(MoveHold.AnotherMove, DiskMoveState.WaitingForAnotherMove)]
    public void AMoveThatCannotGoOnSaysWhatItWaitsFor(MoveHold hold, DiskMoveState state)
    {
        RecordingMove waiting = Move(Primary, Shelf, RecordingMoveStep.Waiting);
        DiskSights live = Nothing with
        {
            Storage = AllThree,
            Moves = [waiting],
            Around = MoveSurroundings.Clear with
            {
                Away = hold is MoveHold.Disk ? new HashSet<OutputRoot> { Shelf } : new HashSet<OutputRoot>(),
                CheckIsRunning = hold is MoveHold.LedgerCheck,
                ACopyIsUnderWay = hold is MoveHold.AnotherMove,
            },
            Used = hold is MoveHold.Use ? new HashSet<RecordingId> { waiting.RecordingId } : new HashSet<RecordingId>(),
        };
        DiskSights rested = Nothing with
        {
            Storage = AllThree,
            Moves = [waiting],
            Resting = new Dictionary<RecordingId, MoveHold> { [waiting.RecordingId] = hold },
        };

        Assert.Equal([state, state], new[] { live, rested }.Select(sights => DiskListing.Of(sights)[0].Move?.State));
    }

    [Fact(DisplayName = "9.3: a disk says it is moving as soon as one of its recordings can go on, and otherwise waits for what the nearest of them waits for")]
    public void ADiskIsMovingAsSoonAsOneRecordingCanGoOn()
    {
        RecordingMove used = Move(Primary, Shelf, RecordingMoveStep.Waiting);
        RecordingMove boundForADiskAway = Move(Primary, Attic, RecordingMoveStep.Waiting);
        DiskSights held = Nothing with
        {
            Storage = AllThree,
            Moves = [boundForADiskAway, used],
            Around = MoveSurroundings.Clear with { Away = new HashSet<OutputRoot> { Attic } },
            Used = new HashSet<RecordingId> { used.RecordingId },
        };

        Assert.Equal(DiskMoveState.WaitingForUse, DiskListing.Of(held)[0].Move?.State);
        Assert.Equal(
            DiskMoveState.Moving,
            DiskListing.Of(held with { Moves = [.. held.Moves, Move(Primary, Shelf, RecordingMoveStep.Waiting)] })[0].Move?.State);
    }

    [Fact(DisplayName = "9.3: while a recording of the disk is copied the move is that copy, and the recordings waiting behind it say nothing of their own")]
    public void TheCopyUnderWaySpeaksForTheDisk()
    {
        DiskSights copying = Nothing with
        {
            Storage = AllThree,
            Moves = [Move(Primary, Shelf, RecordingMoveStep.Waiting), Move(Primary, Shelf, RecordingMoveStep.Copying)],
            Around = MoveSurroundings.Clear with { ACopyIsUnderWay = true },
        };
        DiskSights stopped = copying with { Around = copying.Around with { WrittenTo = new HashSet<OutputRoot> { Shelf } } };

        Assert.Equal(
            [DiskMoveState.Moving, DiskMoveState.WaitingForRecording],
            new[] { copying, stopped }.Select(sights => DiskListing.Of(sights)[0].Move?.State));
    }

    [Fact(DisplayName = "9.3: a move says it is stopping when every recording not finished yet was told to stop, and not while one of them goes on")]
    public void AMoveSaysItIsStoppingWhenEveryRecordingLeftWasToldTo()
    {
        RecordingMove told = Move(Primary, Shelf, RecordingMoveStep.Copying).ToBeStopped(Noon);
        RecordingMove goesOn = Move(Primary, Shelf, RecordingMoveStep.Switched);
        RecordingMove failed = Move(Primary, Shelf, RecordingMoveStep.Failed);
        DiskSights sights = Nothing with { Storage = AllThree };

        Assert.Equal(
            [true, false, false],
            new[] { [told, failed], [told, goesOn], (RecordingMove[])[failed] }
                .Select(moves => DiskListing.Of(sights with { Moves = moves })[0].Move?.Stopping));
    }

    [Fact(DisplayName = "7.4: a recording written to a disk the move does not touch does not hold the move")]
    public void ARecordingOnAnotherDiskDoesNotHoldTheMove()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Storage = AllThree,
            Moves = [Move(Primary, Shelf, RecordingMoveStep.Waiting)],
            Around = new MoveSurroundings(false, new HashSet<OutputRoot> { Attic }),
        });

        Assert.Equal(DiskMoveState.Moving, lines[0].Move?.State);
    }

    [Fact(DisplayName = "9.3: recordings that could not be moved stay told with the disk after the move ended, with how many they are")]
    public void RecordingsThatCouldNotBeMovedStayTold()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Storage = [Room("primary", 40, 100)],
            Moves = [Move(Primary, Shelf, RecordingMoveStep.Done), Move(Primary, Shelf, RecordingMoveStep.Failed)],
        });

        Assert.Equal(new DiskMoveSummary(Shelf, 2, 1, 1, DiskMoveState.Ended), Assert.Single(lines).Move);
    }

    [Fact(DisplayName = "9.3: a disk whose move is all done, or that nobody asked to empty, carries no move")]
    public void ADiskWhoseMoveIsAllDoneCarriesNoMove()
    {
        IReadOnlyList<DiskLine> lines = DiskListing.Of(Nothing with
        {
            Storage = [Room("primary", 40, 100)],
            Moves = [Move(Primary, Shelf, RecordingMoveStep.Done)],
        });

        Assert.Null(Assert.Single(lines).Move);
    }

    [Fact(DisplayName = "9.3: the line of one disk is the one the list gives, and a disk the list leaves out is told by its row alone")]
    public void TheLineOfOneDiskIsTheOneTheListGives()
    {
        DiskSights sights = Nothing with
        {
            Rows = [Row(Shelf, "shelf-a", inUse: false), Row(Attic, "attic", inUse: true)],
            Storage = [Room("primary", 40, 100)],
            Found = [Disk("attic", 70, 200, Attic.Value)],
            FoldersTheAppSees = Seen("attic"),
        };

        Assert.Equal((Attic.Value, "attic", true, DiskState.InUse, null), Standing(DiskListing.LineOf(Attic, sights)));
        Assert.Equal((Shelf.Value, "shelf-a", false, DiskState.NotInUse, null), Standing(DiskListing.LineOf(Shelf, sights)));
    }

    private static StorageRootDto Room(string name, long free, long total, bool writable = true, string? folder = null)
        => new() { Name = name, FreeBytes = free, TotalBytes = total, Writable = writable, Folder = folder };

    private static StorageDiskDto Disk(string folder, long free, long total, string? name = null, string? problem = null)
        => new() { Folder = folder, FreeBytes = free, TotalBytes = total, Name = name, Problem = problem };

    private static RecordingDisk Row(OutputRoot name, string? folder, bool inUse)
        => RecordingDisk.Rehydrate(name, folder is null ? null : new DiskFolder(folder), inUse, isFixed: false, Noon);

    private static RecordingMove Move(OutputRoot from, OutputRoot to, RecordingMoveStep step)
        => RecordingMove.Rehydrate(
            RecordingId.New(),
            from,
            to,
            step,
            step is RecordingMoveStep.Failed ? MoveProblems.Mismatch : null,
            1_000,
            Noon,
            Noon);

    private static HashSet<string> Seen(params string[] folders) => new(folders, StringComparer.Ordinal);

    private static (string? Name, string? Folder, bool InUse, DiskState State, DiskReason? Reason) Standing(DiskLine line)
        => (line.Name?.Value, line.Folder, line.InUse, line.State, line.Reason);
}
