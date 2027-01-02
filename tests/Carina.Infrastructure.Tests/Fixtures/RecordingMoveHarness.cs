using Carina.Domain.Driver;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.Logging.Abstractions;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Fixtures.Recordings;

internal sealed class MovingDriver : IRecordingMoveDriver
{
    private readonly Dictionary<(string Root, string Recording), long> files = [];

    private RecordingMoveDto? last;

    private bool stopInForce;

    public Func<string, string>? WhereTheAppLooks { get; set; }

    public bool DeclaresMoves { get; set; } = true;

    public bool Unreachable { get; set; }

    public HashSet<string> Away { get; } = [];

    public HashSet<string> Unmeasured { get; } = [];

    public Dictionary<string, string> Found { get; } = [];

    public bool KeepsItsDisksToItself { get; set; }

    public int DiskListings { get; private set; }

    public string AwayAnswer { get; set; } = SessionRefusalTitles.OutputUnavailable;

    public string? RefusingToBegin { get; set; }

    public HashSet<string> UnreadableRecordings { get; } = [];

    public string? RefusingToErase { get; set; }

    public bool StopAnswersLate { get; set; }

    public bool PlacesJustBeforeItIsToldToStop { get; set; }

    public List<RecordingMoveRequest> Begun { get; } = [];

    public List<RecordingMoveRequest> Copies { get; } = [];

    public int Listings { get; private set; }

    public int Stops { get; private set; }

    public List<(string Recording, string From, string To)> ErasuresAsked { get; } = [];

    public RecordingMoveDto? Last => last;

    public void Holds(OutputRoot disk, RecordingId recording, long bytes) => Put(disk.Value, recording.Wire, bytes);

    public void Loses(OutputRoot disk, RecordingId recording) => Take(disk.Value, recording.Wire);

    public bool Has(OutputRoot disk, RecordingId recording) => files.ContainsKey((disk.Value, recording.Wire));

    public void Places()
    {
        RecordingMoveDto working = Working() ?? throw new InvalidOperationException("No copy is under way to be placed.");

        Put(working.To, working.RecordingId, files[(working.From, working.RecordingId)]);
        last = working with { State = MoveStates.Placed, BytesCopied = working.BytesTotal };
    }

    public void Fails(string problem)
    {
        RecordingMoveDto working = Working() ?? throw new InvalidOperationException("No copy is under way to fail.");

        last = working with { State = MoveStates.Failed, Problem = problem };
    }

    public void StartsAgain()
    {
        last = null;
        stopInForce = false;
    }

    public Task<DriverCall<RecordingMoveDto>> BeginMoveAsync(RecordingMoveRequest request, CancellationToken cancellationToken)
    {
        Begun.Add(request);

        if (Unanswering<RecordingMoveDto>() is { } unanswered)
        {
            return Task.FromResult(unanswered);
        }

        if (RefusingToBegin is { } refusal)
        {
            return Task.FromResult(Refused<RecordingMoveDto>(refusal));
        }

        if (KeepsSilent(request.From) || KeepsSilent(request.To) || UnreadableRecordings.Contains(request.RecordingId))
        {
            return Task.FromResult(Refused<RecordingMoveDto>(AwayAnswer));
        }

        return Task.FromResult(BeginHere(request));
    }

    public Task<DriverCall<IReadOnlyList<RecordingMoveDto>>> GetMovesAsync(CancellationToken cancellationToken)
    {
        Listings++;

        return Task.FromResult(Unanswering<IReadOnlyList<RecordingMoveDto>>() ?? Listed());
    }

    public Task<DriverCall<IReadOnlyList<RecordingMoveDto>>> StopMovesAsync(CancellationToken cancellationToken)
    {
        Stops++;

        if (Unanswering<IReadOnlyList<RecordingMoveDto>>() is { } unanswered)
        {
            return Task.FromResult(unanswered);
        }

        if (PlacesJustBeforeItIsToldToStop && Working() is not null)
        {
            Places();
        }

        if (StopAnswersLate && Working() is not null)
        {
            stopInForce = true;
            StopAnswersLate = false;

            return Task.FromResult(Refused<IReadOnlyList<RecordingMoveDto>>(SessionRefusalTitles.OutputUnavailable));
        }

        Stop();

        return Task.FromResult(Listed());
    }

    public Task<DriverCall<IReadOnlyList<StorageRootDto>>> GetStorageAsync(CancellationToken cancellationToken)
        => Task.FromResult(
            Unanswering<IReadOnlyList<StorageRootDto>>()
            ?? DriverCall<IReadOnlyList<StorageRootDto>>.Reached(
                [.. Disks.Where(disk => !Away.Contains(disk)).Select(disk => new StorageRootDto
                {
                    Name = disk,
                    FreeBytes = 1_000_000,
                    TotalBytes = Unmeasured.Contains(disk) ? 0 : 2_000_000,
                    Writable = true,
                    Folder = Found.GetValueOrDefault(disk),
                })]));

    public Task<DriverCall<IReadOnlyList<StorageDiskDto>>> GetDisksAsync(CancellationToken cancellationToken)
    {
        DiskListings++;

        if (KeepsItsDisksToItself)
        {
            return Task.FromResult(Refused<IReadOnlyList<StorageDiskDto>>(SessionRefusalTitles.Refused));
        }

        return Task.FromResult(
            Unanswering<IReadOnlyList<StorageDiskDto>>()
            ?? DriverCall<IReadOnlyList<StorageDiskDto>>.Reached(
                [.. Found.Where(disk => !Away.Contains(disk.Key)).Select(disk => new StorageDiskDto
                {
                    Name = disk.Key,
                    Folder = disk.Value,
                    FreeBytes = 1_000_000,
                    TotalBytes = 2_000_000,
                })]));
    }

    public List<string> Disks { get; } = [];

    public Task<DriverCall<RecordingErasedDto>> EraseMoveSourceAsync(
        string recordingId,
        string from,
        string to,
        CancellationToken cancellationToken)
    {
        ErasuresAsked.Add((recordingId, from, to));

        if (Unanswering<RecordingErasedDto>() is { } unanswered)
        {
            return Task.FromResult(unanswered);
        }

        if (KeepsSilent(from) || KeepsSilent(to))
        {
            return Task.FromResult(Refused<RecordingErasedDto>(AwayAnswer));
        }

        if (RefusingToErase is { } refusal)
        {
            return Task.FromResult(Refused<RecordingErasedDto>(refusal));
        }

        return Task.FromResult(EraseHere(recordingId, from, to));
    }

    private bool KeepsSilent(string disk) => Away.Contains(disk) || Unmeasured.Contains(disk);

    private DriverCall<RecordingErasedDto> EraseHere(string recordingId, string from, string to)
    {
        if (!files.TryGetValue((from, recordingId), out long kept))
        {
            return DriverCall<RecordingErasedDto>.Reached(new RecordingErasedDto { FileRemoved = false });
        }

        if (!files.TryGetValue((to, recordingId), out long placed) || placed != kept)
        {
            return Refused<RecordingErasedDto>(MoveProblems.TargetNotInPlace);
        }

        Take(from, recordingId);

        return DriverCall<RecordingErasedDto>.Reached(new RecordingErasedDto { FileRemoved = true });
    }

    private DriverCall<RecordingMoveDto> BeginHere(RecordingMoveRequest request)
    {
        if (Working() is { } working)
        {
            return Asks(working, request)
                ? DriverCall<RecordingMoveDto>.Reached(working)
                : Refused<RecordingMoveDto>(MoveProblems.MoveUnderWay);
        }

        bool placedBefore = last is { State: MoveStates.Placed } placed && Asks(placed, request);

        if (placedBefore && files.ContainsKey((request.To, request.RecordingId)))
        {
            return DriverCall<RecordingMoveDto>.Reached(last!);
        }

        if (!files.TryGetValue((request.From, request.RecordingId), out long bytes))
        {
            return Refused<RecordingMoveDto>(MoveProblems.SourceMissing);
        }

        bool targetThere = files.TryGetValue((request.To, request.RecordingId), out long there);

        if (targetThere && there != bytes)
        {
            return Refused<RecordingMoveDto>(MoveProblems.TargetHoldsAnotherFile);
        }

        if (!targetThere)
        {
            Copies.Add(request);
        }

        stopInForce = false;
        last = new RecordingMoveDto
        {
            RecordingId = request.RecordingId,
            From = request.From,
            To = request.To,
            BytesTotal = bytes,
            State = targetThere ? MoveStates.Verifying : MoveStates.Copying,
        };

        return DriverCall<RecordingMoveDto>.Reached(last);
    }

    private void Put(string disk, string recording, long bytes)
    {
        files[(disk, recording)] = bytes;

        if (SeenByTheApp(disk, recording) is { } seen)
        {
            File.WriteAllBytes(seen, []);
        }
    }

    private void Take(string disk, string recording)
    {
        files.Remove((disk, recording));

        if (SeenByTheApp(disk, recording) is { } seen)
        {
            File.Delete(seen);
        }
    }

    private string? SeenByTheApp(string disk, string recording)
        => WhereTheAppLooks?.Invoke(disk) is { } room && Directory.Exists(room)
            ? Path.Combine(room, RecordingFile.Of(recording))
            : null;

    private void Stop()
    {
        if (Working() is { } working)
        {
            last = working with { State = MoveStates.Stopped };
        }
    }

    private RecordingMoveDto? Working()
    {
        if (stopInForce)
        {
            stopInForce = false;
            Stop();
        }

        return last is { State: MoveStates.Copying or MoveStates.Verifying } ? last : null;
    }

    private DriverCall<IReadOnlyList<RecordingMoveDto>> Listed()
    {
        Working();

        return DriverCall<IReadOnlyList<RecordingMoveDto>>.Reached(last is null ? [] : [last]);
    }

    private DriverCall<T>? Unanswering<T>()
    {
        if (Unreachable)
        {
            return DriverCall<T>.Unreachable("The driver socket refused the connection.");
        }

        return DeclaresMoves
            ? null
            : Refused<T>(SessionRefusalTitles.CapabilityMissing);
    }

    private static DriverCall<T> Refused<T>(string title)
        => DriverCall<T>.Refused(new DriverProblem(title, ["The driver says why in its own words."]));

    private static bool Asks(RecordingMoveDto move, RecordingMoveRequest request)
        => move.RecordingId == request.RecordingId && move.From == request.From && move.To == request.To;
}

internal sealed class EncodesUnderWay : IRecordingEncodes
{
    public HashSet<RecordingId> UnderWay { get; } = [];

    public List<IReadOnlyList<RecordingId>> AskedAtOnce { get; } = [];

    public Task<bool> AnyUnderWayAsync(RecordingId recordingId, CancellationToken cancellationToken)
        => Task.FromResult(UnderWay.Contains(recordingId));

    public Task<IReadOnlySet<RecordingId>> WhichAreUnderWayAsync(
        IReadOnlyCollection<RecordingId> recordings,
        CancellationToken cancellationToken)
    {
        AskedAtOnce.Add([.. recordings]);

        return Task.FromResult<IReadOnlySet<RecordingId>>(recordings.Where(UnderWay.Contains).ToHashSet());
    }

    public Task<EncodesErased> EraseAsync(RecordingId recordingId, CancellationToken cancellationToken)
        => throw new NotSupportedException("A move erases no encode.");
}

internal sealed class CheckWatch : IIntegrityCheckWatch
{
    public bool IsRunning { get; set; }
}

internal sealed class RecordingMoveHarness : IDisposable
{
    public static readonly OutputRoot Bulk = RecordingMatrix.Bulk;

    public static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    public static readonly OutputRoot Attic = new("attic-b-11223344");

    public const long Size = 1_000;

    private readonly TempTree seenByTheApp = new();

    public RecordingMoveHarness()
    {
        OutputRoot[] disks = [Bulk, Shelf, Attic];

        Driver.Disks.AddRange(disks.Select(disk => disk.Value));
        Driver.WhereTheAppLooks = disk => seenByTheApp.Under(disk);
        Mounts.Hold([.. disks.Select(disk => new StorageRootPath(disk, seenByTheApp.HoldingDirectory(disk.Value).Under(disk.Value)))]);
        Sources = new RecordingSources(Mounts, DiskReads, Clock);
    }

    public HandTurnedClock Clock { get; } = new();

    public HeldRecordingMoves Moves { get; } = new();

    public ShelvedRecordings Recordings { get; } = new();

    public MovingDriver Driver { get; } = new();

    public PlannedReservations Reservations { get; } = new();

    public EncodesUnderWay Encodes { get; } = new();

    public HeldOutputRootMounts Mounts { get; } = new();

    public HeldDiskFolderSight Sight { get; } = new();

    public IntegritySettings Mounted
        => new() { OutputRoots = [.. Mounts.All().Where(mounted => !Driver.Found.ContainsKey(mounted.Root.Value))] };

    public BoundedDiskReads DiskReads { get; } = new BoundedDiskReads(TimeProvider.System);

    public RecordingSources Sources { get; }

    public CheckWatch Checks { get; } = new();

    public RecordingMoveMemory Memory { get; private set; } = new();

    public DateTime Now => Clock.GetUtcNow().UtcDateTime;

    public RecordingDisposals Disposals { get; } = new();

    public RecordingMoveDomainService Service => new(Moves, Recordings, Disposals, new UnguardedWrites(), Clock);

    public Task<RecordingMoveRun> TickAsync()
        => new RecordingMoveRound(
            Moves,
            Service,
            Driver,
            Recordings,
            Reservations,
            Encodes,
            Sources,
            new DisksInSight(Sight, Mounted),
            Checks,
            Memory,
            RecordingMoveSettings.Default,
            Clock,
            NullLogger<RecordingMoveRound>.Instance).RunAsync(CancellationToken.None);

    public void TheAppStartsAgain() => Memory = new RecordingMoveMemory();

    public void TheDriverFinds(OutputRoot disk, string folder) => Driver.Found[disk.Value] = folder;

    public void TheAppLosesSightOf(OutputRoot disk)
    {
        Directory.Delete(seenByTheApp.Under(disk.Value), recursive: true);

        if (Driver.Found.TryGetValue(disk.Value, out string? folder))
        {
            Sight.Hidden.Add(folder);
        }
    }

    public void TheAppSeesAgain(OutputRoot disk, params RecordingId[] held)
    {
        seenByTheApp.HoldingDirectory(disk.Value);

        if (Driver.Found.TryGetValue(disk.Value, out string? folder))
        {
            Sight.Hidden.Remove(folder);
        }

        foreach (RecordingId recording in held.Where(recording => Driver.Has(disk, recording)))
        {
            seenByTheApp.Holding($"{disk.Value}/{RecordingMove.FileOf(recording)}", []);
        }
    }

    public void Dispose() => seenByTheApp.Dispose();

    public Recording Kept(OutputRoot disk)
    {
        Recording recording = RecordingMatrix.Settled(RecordingMatrix.Started(disk, 4001), RecordingOutcome.Complete);

        Recordings.Rows.Add(recording);
        Driver.Holds(disk, recording.Id, Size);
        Moves.Keep(new MoveCandidate(
            recording.Id,
            disk,
            Size,
            false,
            recording.ExpectedWindowStart,
            recording.ExpectedWindowEnd));

        return recording;
    }

    public Recording BeingWritten(OutputRoot disk)
    {
        Recording recording = RecordingMatrix.Started(disk, 4002);
        recording.Extend(Now.AddHours(1));

        return InFlight(recording);
    }

    public Recording OverAndUnweighed(OutputRoot disk) => InFlight(RecordingMatrix.Started(disk, 4003));

    private Recording InFlight(Recording recording)
    {
        Recordings.Rows.Add(recording);
        Moves.Keep(new MoveCandidate(
            recording.Id,
            recording.OutputRoot,
            null,
            true,
            recording.ExpectedWindowStart,
            recording.ExpectedWindowEnd));

        return recording;
    }

    public RecordingMove Asked(Recording recording, OutputRoot to)
    {
        RecordingMove waiting = RecordingMove.Asked(
            recording.Id,
            recording.OutputRoot,
            to,
            recording.IsInFlight ? null : Size,
            Now.AddSeconds(Moves.Rows.Count));

        Moves.Hold(waiting);

        return waiting;
    }

    public RecordingMove Row(Recording recording)
        => Moves.Rows.Single(row => row.RecordingId.Equals(recording.Id));

    public RecordingMove? RowOrNone(Recording recording)
        => Moves.Rows.SingleOrDefault(row => row.RecordingId.Equals(recording.Id));

    public async Task<RecordingMove> SwitchedAsync(Recording recording, OutputRoot to)
    {
        Asked(recording, to);
        await TickAsync();
        Driver.Places();
        await TickAsync();

        RecordingMove row = Row(recording);

        return row.Step is RecordingMoveStep.Switched or RecordingMoveStep.Done
            ? row
            : throw new InvalidOperationException($"The move stands at {row.Step}, so this fixture did not bring it to the switch.");
    }
}
