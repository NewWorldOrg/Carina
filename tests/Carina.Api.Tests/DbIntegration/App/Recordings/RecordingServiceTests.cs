using System.Text.Json;

using Carina.Api.Common;
using Carina.Api.Responder.Recordings;
using Carina.Api.Services;
using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Programmes;
using Carina.Domain.Quality;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Persistence;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Api.Tests.DbIntegration.App.Recordings;

[Collection(AppDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class RecordingServiceTests(AppDatabase database) : IAsyncLifetime
{
    private const int Network = 39_101;

    private const string Screens = "https://screens.example";

    private static readonly DateTime Noon = new(2026, 8, 24, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private readonly RaisedApplication application = database.Application(new HandTurnedClock(new DateTimeOffset(Noon)), Screens);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await application.DisposeAsync();

    [Fact]
    public async Task EveryClassTheLedgerHoldsIsStillToldApartOnTheWire()
    {
        Recording written = await WrittenAsync(1);

        JsonElement wire = Wire(RecordingDetailResponder.Of(await DetailAsync(written.Id)));
        JsonElement recording = wire.GetProperty("recording");
        JsonElement reasons = recording.GetProperty("outcomeDetail");

        Assert.Equal(JsonValueKind.Array, reasons.ValueKind);
        Assert.Equal(2, reasons.GetArrayLength());
        Assert.Equal("tuneFailed", reasons[0].GetProperty("fault").GetString());
        Assert.Equal("incompletePsi", reasons[0].GetProperty("tuneFailure").GetString());
        Assert.Equal("the table never completed", reasons[0].GetProperty("note").GetString());
        Assert.Equal("scramblingUnresolved", reasons[1].GetProperty("fault").GetString());
        Assert.Equal(JsonValueKind.Null, reasons[1].GetProperty("tuneFailure").ValueKind);
        Assert.Equal("the card said no", reasons[1].GetProperty("note").GetString());

        JsonElement drops = recording.GetProperty("drops");

        Assert.False(drops.GetProperty("ccMeasured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, drops.GetProperty("ccDroppedPackets").ValueKind);
        Assert.Equal(JsonValueKind.Null, drops.GetProperty("ccTotalPackets").ValueKind);
        Assert.Equal(JsonValueKind.Null, drops.GetProperty("scrambledPackets").ValueKind);

        JsonElement picture = recording.GetProperty("thumbnail");

        Assert.Equal("failed", picture.GetProperty("state").GetString());
        Assert.Equal("sourceOutOfReach", picture.GetProperty("fault").GetString());

        JsonElement broke = wire.GetProperty("interruptions");

        Assert.Equal(2, broke.GetArrayLength());
        Assert.Equal("driverLost", broke[0].GetProperty("fault").GetString());
        Assert.NotEqual(JsonValueKind.Null, broke[0].GetProperty("resumedAt").ValueKind);
        Assert.Equal("diskExhausted", broke[1].GetProperty("fault").GetString());

        JsonElement weighed = wire.GetProperty("reconciliation");

        Assert.True(weighed.GetProperty("sizeObserved").GetBoolean());
        Assert.Equal(1_234_567, weighed.GetProperty("fileSizeBytes").GetInt64());
        Assert.Equal(0.5, weighed.GetProperty("coverage").GetDouble(), 6);
        Assert.True(weighed.GetProperty("stoppedUnasked").GetBoolean());

        JsonElement positions = wire.GetProperty("positions");

        Assert.False(positions.GetProperty("located").GetBoolean());
        Assert.Equal(JsonValueKind.Null, positions.GetProperty("anchorPcr").ValueKind);
        Assert.Empty(positions.GetProperty("buckets").EnumerateArray());
        Assert.Empty(positions.GetProperty("reanchors").EnumerateArray());
    }

    [Fact]
    public async Task TheSameClassesReachTheWireThroughTheListAsThroughTheDetail()
    {
        Recording written = await WrittenAsync(2);

        JsonElement wire = Wire(RecordingListResponder.Of(await ListAsync(OnlyThisOne(written))));
        JsonElement items = wire.GetProperty("items");

        Assert.Equal(1, wire.GetProperty("total").GetInt32());
        Assert.Equal(1, items.GetArrayLength());

        JsonElement row = items[0];

        Assert.Equal(written.Id.Wire, row.GetProperty("id").GetString());
        Assert.Equal("truncated", row.GetProperty("outcome").GetString());
        Assert.Equal("ended", row.GetProperty("standing").GetString());
        Assert.Equal(2, row.GetProperty("outcomeDetail").GetArrayLength());
        Assert.Equal("tuneFailed", row.GetProperty("outcomeDetail")[0].GetProperty("fault").GetString());
        Assert.False(row.GetProperty("drops").GetProperty("ccMeasured").GetBoolean());
        Assert.Equal("failed", row.GetProperty("thumbnail").GetProperty("state").GetString());
        Assert.Equal("sourceOutOfReach", row.GetProperty("thumbnail").GetProperty("fault").GetString());
    }

    [Fact]
    public async Task ARecordingThatWasCountedReachesTheWireWithBothNumbersBesideTheFlag()
    {
        RecordingId id = RecordingId.New();
        Recording recording = Begin(id, 3);

        recording.Measure(
            DropCounters.Counted(7, 1000),
            DropTimeline.Rehydrate(900_000, [new DropBucket(12, 7, 0)], []),
            null,
            2,
            Noon.AddMinutes(1));

        await AddAsync(recording);

        JsonElement wire = Wire(RecordingDetailResponder.Of(await DetailAsync(id)));
        JsonElement drops = wire.GetProperty("recording").GetProperty("drops");

        Assert.True(drops.GetProperty("ccMeasured").GetBoolean());
        Assert.Equal(7, drops.GetProperty("ccDroppedPackets").GetInt64());
        Assert.Equal(1000, drops.GetProperty("ccTotalPackets").GetInt64());
        Assert.Equal(2, drops.GetProperty("eovfCount").GetInt64());

        JsonElement positions = wire.GetProperty("positions");

        Assert.True(positions.GetProperty("located").GetBoolean());
        Assert.Equal(900_000, positions.GetProperty("anchorPcr").GetInt64());
        Assert.Equal(12, positions.GetProperty("buckets")[0].GetProperty("second").GetInt32());
        Assert.Equal(7, positions.GetProperty("buckets")[0].GetProperty("continuity").GetInt64());
    }

    [Fact(DisplayName = "where a recording stands with the encoder reaches the wire beside its outcome")]
    public async Task WhereARecordingStandsWithTheEncoderReachesTheWireBesideItsOutcome()
    {
        Recording encoded = await WrittenAsync(4);
        Recording untouched = await WrittenAsync(5);

        await EncodedAsync(encoded);

        JsonElement made = Wire(RecordingDetailResponder.Of(await DetailAsync(encoded.Id)));
        JsonElement none = Wire(RecordingDetailResponder.Of(await DetailAsync(untouched.Id)));

        Assert.Equal("completed", Standing(made));
        Assert.Equal("notEncoded", Standing(none));
    }

    [Fact(DisplayName = "1.5: while a recording's file is being taken off its disk, a move asked for that recording is refused and writes no row")]
    public async Task AMoveAskedWhileTheFileIsBeingTakenAwayIsRefused()
    {
        HeldEraser eraser = new();
        await using RaisedApplication erasing = Erasing(eraser);
        Recording written = await WrittenAsync(6);
        Task<ServiceResult<RecordingDiscarded, RecordingFailure>> discarding = DiscardAsync(erasing, written.Id);
        await eraser.Reached.Task;

        MoveAsked asked = await AskAsync(erasing, written.Id);

        eraser.Release.SetResult();

        Assert.NotNull(asked.Refusal);
        Assert.True((await discarding).IsSuccess);
        Assert.DoesNotContain(await MovesAsync(), row => row.RecordingId.Equals(written.Id));
    }

    [Fact(DisplayName = "1.5: when the process stops after the file is gone and before the row is, the next process holds nothing against the recording — a move may be asked, and throwing it away again withdraws that move and takes the row")]
    public async Task AProcessThatStoppedBetweenTheFileAndTheRowLeavesNothingHeld()
    {
        Recording written = await WrittenAsync(7);
        HeldEraser before = Free();

        await using (RaisedApplication stopping = database.Application(
            new HandTurnedClock(new DateTimeOffset(Noon)),
            Screens,
            services =>
            {
                services.AddSingleton<IRecordingFileEraser>(before);
                RegisteredServices.Wrap<IRecordingDirectory>(services, inner => new DirectoryThatStopsBeforeTheRowGoes(inner));
            }))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => DiscardAsync(stopping, written.Id));
        }

        HeldEraser after = Free();
        await using RaisedApplication started = Erasing(after);
        bool rowLeft = await IsInTheLedgerAsync(written.Id);

        MoveAsked asked = await AskAsync(started, written.Id);
        ServiceResult<RecordingDiscarded, RecordingFailure> again = await DiscardAsync(started, written.Id);

        Assert.True(rowLeft);
        Assert.Equal(new MoveAsked(null, Shelf, 1, 0), asked);
        Assert.True(again.IsSuccess);
        Assert.Equal([written.OutputRoot], before.ErasedFrom);
        Assert.Equal([written.OutputRoot], after.ErasedFrom);
        Assert.False(await IsInTheLedgerAsync(written.Id));
        Assert.DoesNotContain(await MovesAsync(), row => row.RecordingId.Equals(written.Id));
    }

    [Fact(DisplayName = "1.5: when the process stops after the switch and before the old file is removed, the next process does not throw the recording away until the move has ended, and then takes the file from the disk it was moved to")]
    public async Task AProcessThatStoppedBetweenTheSwitchAndTheSourceRemovalKeepsTheRecording()
    {
        Recording written = await WrittenAsync(8);

        await using (RaisedApplication stopping = Erasing(Free()))
        {
            await SwitchedAsync(stopping, written.Id);
        }

        HeldEraser eraser = Free();
        await using RaisedApplication started = Erasing(eraser);

        ServiceResult<RecordingDiscarded, RecordingFailure> refused = await DiscardAsync(started, written.Id);

        Assert.Equal((false, RecordingFailure.BeingMoved), (refused.IsSuccess, refused.ErrorType));
        Assert.Empty(eraser.ErasedFrom);
        Assert.True(await IsInTheLedgerAsync(written.Id));

        await TheSourceIsRemovedAsync(started, written.Id);
        ServiceResult<RecordingDiscarded, RecordingFailure> taken = await DiscardAsync(started, written.Id);

        Assert.True(taken.IsSuccess);
        Assert.Equal([Shelf], eraser.ErasedFrom);
        Assert.False(await IsInTheLedgerAsync(written.Id));
    }

    private static string? Standing(JsonElement wire)
        => wire.GetProperty("recording").GetProperty("encode").GetProperty("standing").GetString();

    private async Task EncodedAsync(Recording recording)
    {
        EncodeProfile profile = EncodeProfile.Define(
            EncodeProfileId.New(),
            new EncodeLabel("Viewing"),
            EncodeCodec.H264,
            EncodeResolution.AsSource,
            Deinterlace.EveryFrame,
            new ConstantRateFactor(22),
            new ConstantQuantiser(24),
            Noon);
        EncodeDestination destination = EncodeDestination.Define(
            EncodeDestinationId.New(),
            new EncodeLabel("Shelf"),
            new OutputRoot("encodes"),
            profile.Id,
            Noon);
        EncodeJob job = EncodeJob.Queue(
            EncodeJobId.New(),
            recording.Id,
            profile.Id,
            destination.Id,
            destination.OutputRoot,
            Noon.AddHours(1));

        job.Start(Noon.AddHours(1).AddMinutes(1));
        job.Name(EncodeFileName.Artefact(recording.Id, profile.Id));
        job.Complete(Noon.AddHours(2));

        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        context.Add(profile);
        context.Add(destination);
        context.Add(job);
        await context.SaveChangesAsync();
    }

    private static RecordingQuery OnlyThisOne(Recording recording)
        => RecordingQuery.For(
               null,
               null,
               conditions: new RecordingConditions
               {
                   Channels = [new ProgrammeService(recording.NetworkId.Value, recording.ServiceId.Value)],
               })
           ?? throw new InvalidOperationException("The query this test asks for is one the guard takes.");

    private static JsonElement Wire<T>(T responder)
        => JsonDocument.Parse(JsonSerializer.Serialize(responder, WireJson.Options)).RootElement.Clone();

    private static Recording Begin(RecordingId id, int eventId)
        => Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(Network), new ServiceId(1024 + eventId), new EventId(eventId), Noon),
            new OutputRoot("bulk"),
            RecordingFileName.For(id, ".m2ts"),
            Noon,
            Noon.AddHours(1),
            new ProgrammeSnapshot(
                "A programme",
                "What it is about",
                string.Empty,
                [],
                Noon,
                AudioMode.Undetermined,
                ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            Noon,
            new TunerDeviceId("pt3-0"));

    private async Task AddAsync(Recording recording)
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        context.Add(recording);
        await context.SaveChangesAsync();
    }

    private async Task<Recording> WrittenAsync(int eventId)
    {
        RecordingId id = RecordingId.New();
        Recording recording = Begin(id, eventId);

        recording.Wrote(TimeSpan.FromMinutes(30));
        recording.Interrupt(RecordingFault.DriverLost, Noon.AddMinutes(5));
        recording.Resume(Noon.AddMinutes(6));
        recording.Interrupt(RecordingFault.DiskExhausted, Noon.AddMinutes(9));
        recording.Note(new OutcomeDetail(
            RecordingFault.TuneFailed,
            TuneFailureKind.IncompletePsi,
            "the table never completed",
            Noon.AddMinutes(10)));
        recording.Note(new OutcomeDetail(
            RecordingFault.ScramblingUnresolved,
            null,
            "the card said no",
            Noon.AddMinutes(11)));
        recording.Settle(RecordingOutcome.Truncated, 1_234_567, Noon.AddMinutes(30));
        recording.Illustrate(ThumbnailState.Failed, ThumbnailFault.SourceOutOfReach);

        await AddAsync(recording);

        return recording;
    }

    private async Task<RecordingSeen> DetailAsync(RecordingId id)
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();
        ServiceResult<RecordingSeen, RecordingFailure> seen = await scope.ServiceProvider.GetRequiredService<RecordingService>()
            .DetailAsync(id, null, Cancel);

        return seen.Data ?? throw new InvalidOperationException("The recording this test wrote is not in the ledger.");
    }

    private RaisedApplication Erasing(IRecordingFileEraser eraser)
        => database.Application(
            new HandTurnedClock(new DateTimeOffset(Noon)),
            Screens,
            services => services.AddSingleton(eraser));

    private static async Task<ServiceResult<RecordingDiscarded, RecordingFailure>> DiscardAsync(
        RaisedApplication raised,
        RecordingId id)
    {
        await using AsyncServiceScope scope = raised.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<RecordingService>().DiscardAsync(id, Cancel);
    }

    private static async Task<MoveAsked> AskAsync(RaisedApplication raised, RecordingId id)
    {
        await using AsyncServiceScope scope = raised.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<RecordingMoveDomainService>()
            .AskAsync(MoveWish.These([id]), Shelf, [new MoveTarget(Shelf, long.MaxValue, Int128.Zero)], Cancel);
    }

    private static HeldEraser Free()
    {
        HeldEraser eraser = new();
        eraser.Release.SetResult();

        return eraser;
    }

    private static async Task SwitchedAsync(RaisedApplication raised, RecordingId id)
    {
        await AskAsync(raised, id);

        await using AsyncServiceScope scope = raised.Services.CreateAsyncScope();
        RecordingMoveDomainService service = scope.ServiceProvider.GetRequiredService<RecordingMoveDomainService>();
        IRecordingMoveRepository moves = scope.ServiceProvider.GetRequiredService<IRecordingMoveRepository>();
        RecordingMove waiting = await moves.FindAsync(id, Cancel)
            ?? throw new InvalidOperationException("The move this test asked for left no row.");
        RecordingMove copying = await service.BeginAsync(waiting, Cancel)
            ?? throw new InvalidOperationException("The copy this test needs was not begun.");

        if (!await service.SwitchAsync(copying, Cancel))
        {
            throw new InvalidOperationException("The switch this test needs was not made.");
        }
    }

    private static async Task TheSourceIsRemovedAsync(RaisedApplication raised, RecordingId id)
    {
        await using AsyncServiceScope scope = raised.Services.CreateAsyncScope();
        IRecordingMoveRepository moves = scope.ServiceProvider.GetRequiredService<IRecordingMoveRepository>();
        RecordingMove switched = await moves.FindAsync(id, Cancel)
            ?? throw new InvalidOperationException("The switched row this test needs is gone.");

        if (!await moves.StepAsync(switched, switched.Finished(Noon.AddHours(3)), Cancel))
        {
            throw new InvalidOperationException("The move this test needs was not ended.");
        }
    }

    private async Task<bool> IsInTheLedgerAsync(RecordingId id)
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IRecordingDirectory>().FindAsync(id, Cancel) is not null;
    }

    private async Task<IReadOnlyList<RecordingMove>> MovesAsync()
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IRecordingMoveRepository>().ListAsync(Cancel);
    }

    private async Task<RecordingPage> ListAsync(RecordingQuery query)
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();
        ServiceResult<RecordingPage> page = await scope.ServiceProvider.GetRequiredService<RecordingService>()
            .ListAsync(query, null, Cancel);

        return page.Data ?? throw new InvalidOperationException("The list this test asked for was refused.");
    }

    private sealed class HeldEraser : IRecordingFileEraser
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<OutputRoot> ErasedFrom { get; } = [];

        public async Task<RecordingErasure> EraseAsync(RecordingId id, OutputRoot root, CancellationToken cancellationToken)
        {
            ErasedFrom.Add(root);
            Reached.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);

            return RecordingErasure.Erased(1);
        }

        public Task<RecordingErasure> EraseWhereNoFileIsExpectedAsync(
            RecordingId id,
            OutputRoot root,
            CancellationToken cancellationToken)
            => EraseAsync(id, root, cancellationToken);
    }

    private sealed class DirectoryThatStopsBeforeTheRowGoes(IRecordingDirectory inner) : IRecordingDirectory
    {
        public Task<RecordingErasureNote> NoteErasureAsync(
            RecordingId id,
            RecordingErasure erasure,
            DateTime at,
            CancellationToken cancellationToken)
            => inner.NoteErasureAsync(id, erasure, at, cancellationToken);

        public Task<RecordingListing> ListAsync(RecordingQuery query, QualityBands bands, CancellationToken cancellationToken)
            => inner.ListAsync(query, bands, cancellationToken);

        public Task<Recording?> FindAsync(RecordingId id, CancellationToken cancellationToken) => inner.FindAsync(id, cancellationToken);

        public Task<RecordingHalt> HaltAsync(RecordingId id, RecordingStopReason reason, DateTime at, CancellationToken cancellationToken)
            => inner.HaltAsync(id, reason, at, cancellationToken);

        public Task<RecordingDiscard> DiscardAsync(RecordingId id, OutputRoot erasedFrom, CancellationToken cancellationToken)
            => Task.FromException<RecordingDiscard>(new InvalidOperationException("The process stopped before the row was taken away."));
    }
}
