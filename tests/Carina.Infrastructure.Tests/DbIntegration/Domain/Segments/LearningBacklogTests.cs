using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Segments;

[Trait("Category", "DbIntegration")]
public sealed class LearningBacklogTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Noon = new(2026, 10, 7, 12, 0, 0, DateTimeKind.Utc);

    private static readonly ExtractionVersion Newer = new(LearningData.ExtractionVersion + 1, ExtractionOrigin.RecordingFile);

    private static readonly ExtractionVersion Reduced = new(LearningData.ExtractionVersion, ExtractionOrigin.ReducedCopy);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    private int nextEvent = 8_000;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "the recordings waiting to be read are the ended ones the record says wait or that have none, under the roots named, the most recently started first, a page at a time")]
    public async Task TheRecordingsWaitingAreThoseTheRecordSaysWait()
    {
        OutputRoot root = new($"backlog-{Guid.NewGuid():N}");
        List<(Recording Recording, LearningExtraction? Record)> kept = [];

        foreach ((LearningExtractionState State, ExtractionVersion Version, int Failures, TimeSpan SettledAfterTheStart) shape in Shapes())
        {
            Recording recording = await RecordedAsync(root, Noon.AddMinutes(-kept.Count * 7));
            LearningExtraction record = Record(recording, shape.State, shape.Version, shape.Failures, shape.SettledAfterTheStart);

            await AddAsync(record);
            kept.Add((recording, record));
        }

        Recording unread = await RecordedAsync(root, Noon.AddMinutes(5));
        Recording beingWritten = await RecordedAsync(root, Noon.AddMinutes(6), ended: false);
        Recording elsewhere = await RecordedAsync(new OutputRoot($"elsewhere-{Guid.NewGuid():N}"), Noon.AddMinutes(7));
        Recording failed = await RecordedAsync(root, Noon.AddMinutes(8), failed: true);
        Recording failedWaiting = await RecordedAsync(root, Noon.AddMinutes(9), failed: true);
        await AddAsync(LearningExtraction.Waiting(failedWaiting.Id, ProgrammeCopy.Of(failedWaiting, null), Noon));
        kept.Add((unread, null));

        IReadOnlyList<BackloggedRecording> awaiting = await AwaitingAsync(root, 100);

        RecordingId[] expected =
        [
            .. kept
                .Where(pair => pair.Record?.AwaitsReading(ExtractionVersion.Current, pair.Recording.StoppedAtActual) ?? true)
                .OrderByDescending(pair => pair.Recording.StartedAtActual)
                .Select(pair => pair.Recording.Id),
        ];
        Assert.Equal(7, expected.Length);
        Assert.Equal(expected, awaiting.Select(next => next.Recording.Id));
        Assert.Null(awaiting[0].Record);
        Assert.All(awaiting.Skip(1), next => Assert.Equal(next.Recording.Id, next.Record?.RecordingId));
        Assert.DoesNotContain(awaiting, next => new[] { beingWritten, elsewhere, failed, failedWaiting }.Any(left => left.Id.Equals(next.Recording.Id)));
        Assert.Equal(expected[..2], (await AwaitingAsync(root, 2)).Select(next => next.Recording.Id));
        Assert.Equal(expected[2..5], (await AwaitingAsync(root, 3, skip: 2)).Select(next => next.Recording.Id));
        Assert.Empty(await AwaitingAsync(root, 3, skip: expected.Length));
        Assert.Single(await AwaitingAsync(elsewhere.OutputRoot, 100));
    }

    [Fact(DisplayName = "a recording being written is not waiting to be read though its record says it waits, and one thrown away waits no longer")]
    public async Task OnlyAnEndedRecordingThatIsStillKeptIsWaiting()
    {
        OutputRoot root = new($"backlog-{Guid.NewGuid():N}");
        Recording beingWritten = await RecordedAsync(root, Noon, ended: false);
        Recording ended = await RecordedAsync(root, Noon.AddMinutes(-60));

        foreach (Recording recording in new[] { beingWritten, ended })
        {
            await AddAsync(LearningExtraction.Waiting(recording.Id, ProgrammeCopy.Of(recording, null), Noon));
        }

        Assert.Equal(ended.Id, Assert.Single(await AwaitingAsync(root, 100)).Recording.Id);

        await ThrowAwayAsync(ended.Id);

        Assert.Empty(await AwaitingAsync(root, 100));
    }

    [Fact(DisplayName = "a record read or partway is given whether captions are shown once the captions are ready, and again once either changes")]
    public async Task ARecordIsGivenWhetherCaptionsAreShownOnceTheCaptionsAreReady()
    {
        OutputRoot root = new($"captions-{Guid.NewGuid():N}");
        DateTime captioned = Noon.AddHours(1);
        Recording ready = await CaptionedAsync(root, Noon, CaptionState.Ready, captioned);
        Recording partway = await CaptionedAsync(root, Noon.AddMinutes(-60), CaptionState.Ready, captioned);
        Recording given = await CaptionedAsync(root, Noon.AddMinutes(-120), CaptionState.Ready, captioned);
        Recording retaken = await CaptionedAsync(root, Noon.AddMinutes(-180), CaptionState.Ready, captioned.AddHours(2));
        Recording reread = await CaptionedAsync(root, Noon.AddMinutes(-240), CaptionState.Ready, captioned);
        Recording without = await CaptionedAsync(root, Noon.AddMinutes(-300), CaptionState.Absent, captioned);
        Recording pending = await CaptionedAsync(root, Noon.AddMinutes(-360), CaptionState.Pending, captioned);
        Recording nothingRead = await CaptionedAsync(root, Noon.AddMinutes(-420), CaptionState.Ready, captioned);
        Recording waiting = await CaptionedAsync(root, Noon.AddMinutes(-480), CaptionState.Ready, captioned);

        await AddAsync(Read(ready, LearningExtractionState.Done, TimeSpan.FromSeconds(1300), captioned.AddMinutes(-30)));
        await AddAsync(Read(partway, LearningExtractionState.Partial, TimeSpan.FromSeconds(300), captioned.AddMinutes(-30)));
        await AddAsync(Read(given, LearningExtractionState.Done, TimeSpan.FromSeconds(600), captioned.AddMinutes(-30)));
        await AddAsync(Read(retaken, LearningExtractionState.Done, TimeSpan.FromSeconds(600), captioned.AddMinutes(-30)));
        await AddAsync(Read(reread, LearningExtractionState.Done, TimeSpan.FromSeconds(600), captioned.AddHours(3)));
        await AddAsync(Read(without, LearningExtractionState.Done, TimeSpan.FromSeconds(600), captioned.AddMinutes(-30)));
        await AddAsync(Read(pending, LearningExtractionState.Done, TimeSpan.FromSeconds(600), captioned.AddMinutes(-30)));
        await AddAsync(Read(nothingRead, LearningExtractionState.Partial, TimeSpan.Zero, captioned.AddMinutes(-30)));
        await AddAsync(LearningExtraction.Waiting(waiting.Id, ProgrammeCopy.Of(waiting, null), Noon));

        foreach (Recording shown in new[] { given, retaken, reread })
        {
            await KeepAsync(Presence(shown, captioned.AddHours(1)));
            await KeepAsync(Lines(shown, captioned.AddHours(1)));
        }

        IReadOnlyList<UncaptionedRecording> uncaptioned = await UncaptionedAsync(root, 100);

        Assert.Equal(
            [(ready.Id, true, true), (partway.Id, true, true), (retaken.Id, true, true), (reread.Id, true, true), (without.Id, false, false)],
            uncaptioned.Select(next => (next.Record.RecordingId, next.HasCaptions, next.LacksPresence)));
        Assert.Equal([retaken.Id, reread.Id], (await UncaptionedAsync(root, 2, skip: 2)).Select(next => next.Record.RecordingId));
    }

    [Fact(DisplayName = "BR-CD-038: a record given whether captions are shown before is given its caption lines alone, and is not handed over again once it holds them")]
    public async Task ARecordGivenBeforeIsGivenItsCaptionLinesAlone()
    {
        OutputRoot root = new($"lines-{Guid.NewGuid():N}");
        DateTime captioned = Noon.AddHours(1);
        Recording before = await CaptionedAsync(root, Noon, CaptionState.Ready, captioned);
        await AddAsync(Read(before, LearningExtractionState.Done, TimeSpan.FromSeconds(600), captioned.AddMinutes(-30)));
        await KeepAsync(Presence(before, captioned.AddMinutes(1)));

        UncaptionedRecording next = Assert.Single(await UncaptionedAsync(root, 100));
        Assert.Equal((before.Id, true, false), (next.Record.RecordingId, next.HasCaptions, next.LacksPresence));

        await KeepAsync(Lines(before, captioned.AddMinutes(-1)));
        Assert.False(Assert.Single(await UncaptionedAsync(root, 100)).LacksPresence);

        await KeepAsync(Lines(before, captioned.AddMinutes(1)));
        Assert.Empty(await UncaptionedAsync(root, 100));
    }

    [Fact(DisplayName = "BR-CD-038: a recording without captions is handed over once, until it holds a chunk of caption lines, however old, and one whose captions failed never is")]
    public async Task ARecordingWithoutCaptionsIsHandedOverOnce()
    {
        OutputRoot root = new($"absent-{Guid.NewGuid():N}");
        DateTime captioned = Noon.AddHours(1);
        Recording without = await CaptionedAsync(root, Noon, CaptionState.Absent, captioned);
        Recording failed = await CaptionedAsync(root, Noon.AddMinutes(-60), CaptionState.Failed, captioned);
        await AddAsync(Read(without, LearningExtractionState.Done, TimeSpan.FromSeconds(600), captioned.AddMinutes(-30)));
        await AddAsync(Read(failed, LearningExtractionState.Done, TimeSpan.FromSeconds(600), captioned.AddMinutes(-30)));

        UncaptionedRecording next = Assert.Single(await UncaptionedAsync(root, 100));
        Assert.Equal((without.Id, false, false), (next.Record.RecordingId, next.HasCaptions, next.LacksPresence));

        await KeepAsync(Lines(without, captioned.AddMinutes(-1)));
        Assert.Empty(await UncaptionedAsync(root, 100));
    }

    [Fact(DisplayName = "BR-CD-038: a recording thrown away is handed over no more, and the caption lines it was given stay")]
    public async Task ARecordingThrownAwayLeavesItsLines()
    {
        OutputRoot root = new($"thrown-{Guid.NewGuid():N}");
        DateTime captioned = Noon.AddHours(1);
        Recording thrown = await CaptionedAsync(root, Noon, CaptionState.Ready, captioned);
        await AddAsync(Read(thrown, LearningExtractionState.Done, TimeSpan.FromSeconds(600), captioned.AddMinutes(-30)));
        await KeepAsync(Lines(thrown, captioned.AddMinutes(1)));
        Assert.Single(await UncaptionedAsync(root, 100));

        await ThrowAwayAsync(thrown.Id);

        await using AsyncServiceScope scope = container.CreateAsyncScope();
        LearningDataBlock? kept = await Data(scope).FindAsync(thrown.Id, LearningDataKind.CaptionLines, 0, Cancel);
        Assert.Empty(await UncaptionedAsync(root, 100));
        Assert.True(kept?.TryRead(out LearningDataPart? part) is true && part.Count is 1);
    }

    private static LearningDataBlock Presence(Recording recording, DateTime at)
        => LearningDataBlock.Of(recording.Id, LearningDataPart.OfCaptions(0, [0, 1, 1, 0]), ExtractionVersion.Current, at);

    private static LearningDataBlock Lines(Recording recording, DateTime at)
        => LearningDataBlock.Of(
            recording.Id,
            LearningDataPart.OfCaptionLines(0, [new CaptionLineStart(TimeSpan.FromSeconds(1.5), CaptionLineKind.SongMark)]),
            ExtractionVersion.Current,
            at);

    private static IEnumerable<(LearningExtractionState, ExtractionVersion, int, TimeSpan)> Shapes()
    {
        TimeSpan beforeTheEnd = TimeSpan.FromMinutes(10);
        TimeSpan afterTheEnd = TimeSpan.FromMinutes(45);

        yield return (LearningExtractionState.Waiting, ExtractionVersion.Current, 0, afterTheEnd);
        yield return (LearningExtractionState.Failed, ExtractionVersion.Current, LearningExtraction.MostRetries, afterTheEnd);
        yield return (LearningExtractionState.Failed, ExtractionVersion.Current, LearningExtraction.MostRetries + 1, afterTheEnd);
        yield return (LearningExtractionState.Done, ExtractionVersion.Current, 0, afterTheEnd);
        yield return (LearningExtractionState.Done, Reduced, 0, afterTheEnd);
        yield return (LearningExtractionState.Done, Newer, 0, afterTheEnd);
        yield return (LearningExtractionState.Partial, ExtractionVersion.Current, 0, beforeTheEnd);
        yield return (LearningExtractionState.Partial, ExtractionVersion.Current, 0, afterTheEnd);
        yield return (LearningExtractionState.Partial, Reduced, 0, afterTheEnd);
        yield return (LearningExtractionState.Following, ExtractionVersion.Current, 0, afterTheEnd);
    }

    private static LearningExtraction Record(
        Recording recording,
        LearningExtractionState state,
        ExtractionVersion version,
        int failures,
        TimeSpan settledAfterTheStart)
        => LearningExtraction.Rehydrate(
            recording.Id,
            state,
            version,
            TimeSpan.FromMinutes(5),
            [],
            null,
            failures > 0 ? new ExtractionFailureDetail(ExtractionFailure.Other, "it stopped") : null,
            failures,
            ProgrammeCopy.Of(recording, null),
            recording.StartedAtActual,
            recording.StartedAtActual + settledAfterTheStart);

    private static LearningExtraction Read(Recording recording, LearningExtractionState state, TimeSpan through, DateTime settled)
        => LearningExtraction.Rehydrate(
            recording.Id,
            state,
            ExtractionVersion.Current,
            through,
            [],
            null,
            null,
            0,
            ProgrammeCopy.Of(recording, null),
            recording.StartedAtActual,
            settled);

    private async Task<Recording> CaptionedAsync(OutputRoot root, DateTime startedAt, CaptionState state, DateTime captioned)
        => await RecordedAsync(root, startedAt, captions: (state, captioned));

    private async Task<Recording> RecordedAsync(
        OutputRoot root,
        DateTime startedAt,
        bool ended = true,
        (CaptionState State, DateTime At)? captions = null,
        bool failed = false)
    {
        RecordingId id = RecordingId.New();
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(40_003), new ServiceId(60_003), new EventId(++nextEvent), startedAt),
            root,
            RecordingFileName.For(id, ".m2ts"),
            startedAt,
            startedAt.AddMinutes(30),
            new ProgrammeSnapshot(
                "架空の番組",
                "架空のあらすじ",
                string.Empty,
                [new ProgrammeGenre(7, 0)],
                startedAt,
                AudioMode.Stereo,
                ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            startedAt);

        if (failed)
        {
            recording.Note(new OutcomeDetail(RecordingFault.RefusedByDiskPrecheck, null, string.Empty, startedAt.AddMinutes(1)));
            recording.Settle(RecordingOutcome.Failed, 0, startedAt.AddMinutes(1));
        }
        else if (ended)
        {
            recording.Wrote(TimeSpan.FromMinutes(30));
            recording.Abort(startedAt.AddMinutes(30));
            recording.Settle(RecordingOutcome.Complete, 3_400_000, startedAt.AddMinutes(30));
        }

        if (captions is { } taken)
        {
            recording.Caption(taken.State, taken.State is CaptionState.Ready ? 2 : null, taken.At);
        }

        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        context.Add(recording);
        await context.SaveChangesAsync();

        return recording;
    }

    private async Task AddAsync(LearningExtraction extraction)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Extractions(scope).AddAsync(extraction, Cancel);
    }

    private async Task KeepAsync(LearningDataBlock block)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Data(scope).KeepAsync(block, Cancel);
    }

    private async Task<IReadOnlyList<BackloggedRecording>> AwaitingAsync(OutputRoot root, int atMost, int skip = 0)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Backlog(scope).AwaitingAsync([root], skip, atMost, Cancel);
    }

    private async Task ThrowAwayAsync(RecordingId recording)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<Recording>().Where(kept => kept.Id == recording).ExecuteDeleteAsync(Cancel));
    }

    private async Task<IReadOnlyList<UncaptionedRecording>> UncaptionedAsync(OutputRoot root, int atMost, int skip = 0)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        IReadOnlyList<UncaptionedRecording> page = await Backlog(scope).UncaptionedAsync(skip, atMost, Cancel);
        RecordingId[] under = await scope.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<Recording>()
            .Where(recording => recording.OutputRoot == root)
            .Select(recording => recording.Id)
            .ToArrayAsync(Cancel);

        return [.. page.Where(next => under.Contains(next.Record.RecordingId))];
    }

    private static ILearningBacklog Backlog(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ILearningBacklog>();

    private static ILearningDataRepository Data(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ILearningDataRepository>();

    private static ILearningExtractionRepository Extractions(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ILearningExtractionRepository>();
}
