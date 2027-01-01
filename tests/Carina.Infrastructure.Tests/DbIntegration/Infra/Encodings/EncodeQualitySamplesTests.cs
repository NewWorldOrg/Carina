using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Integrity;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Encodings;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class EncodeQualitySamplesTests : IAsyncLifetime, IDisposable
{
    private static readonly DateTime Began = new(2099, 1, 1, 3, 0, 0, DateTimeKind.Utc);

    private static readonly OutputRoot Shelf = new("quality-samples");

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly TempTree tree = new();

    private readonly List<RecordingId> recorded = [];

    private readonly ServiceProvider container;

    public EncodeQualitySamplesTests(RepositoryDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        container = database.Infrastructure(services => services.AddSingleton(new EncodePlaces(
            new OutputRootMounts(new IntegritySettings { OutputRoots = [new StorageRootPath(Shelf, tree.Root)] }),
            new EncodeSettings())));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using (AsyncServiceScope clearing = container.CreateAsyncScope())
        {
            await Context(clearing).Set<Recording>().Where(recording => recorded.Contains(recording.Id)).ExecuteDeleteAsync(Cancel);
        }

        await container.DisposeAsync();
    }

    public void Dispose() => tree.Dispose();

    [Fact(DisplayName = "the sample comes from the newest recording that ended with a file, runs eleven minutes or longer and is still on this machine")]
    public async Task TheSampleComesFromTheNewestRecordingLongEnoughAndStillHere()
    {
        Recording older = await EndedAsync(Began, TimeSpan.FromMinutes(30));
        Recording newest = await EndedAsync(Began.AddHours(2), TimeSpan.FromMinutes(11));
        await EndedAsync(Began.AddHours(3), TimeSpan.FromMinutes(11) - TimeSpan.FromSeconds(1));
        await EndedAsync(Began.AddHours(4), TimeSpan.FromMinutes(30), RecordingOutcome.Failed);
        await EndedAsync(Began.AddHours(5), TimeSpan.FromMinutes(30), onDisk: false);
        await EndedAsync(Began.AddHours(6), TimeSpan.FromMinutes(30), root: new OutputRoot("unmounted"));
        await BegunAsync(Began.AddHours(7), Shelf);

        EncodeQualitySource? source = await NewestAsync();

        Assert.Equal(new EncodeQualitySource(tree.Under(newest.FileName.Value), newest.ServiceId), source);
        Assert.NotEqual(tree.Under(older.FileName.Value), source!.Path);
    }

    [Fact(DisplayName = "7.4: the recording a sample is cut from is marked as being read until the sample is let go, and one looked at and passed over is not left marked")]
    public async Task TheRecordingASampleIsCutFromIsMarkedAsBeingReadUntilItIsLetGo()
    {
        Recording taken = await EndedAsync(Began, TimeSpan.FromMinutes(30));
        Recording passedOver = await EndedAsync(Began.AddHours(1), TimeSpan.FromMinutes(30), onDisk: false);
        RecordingReads reads = container.GetRequiredService<EncodePlaces>().Reads;

        EncodeQualitySource? source = await NewestAsync();

        Assert.Equal(tree.Under(taken.FileName.Value), source?.Path);
        Assert.True(reads.IsBeingRead(taken.Id));
        Assert.False(reads.IsBeingRead(passedOver.Id));

        source!.Dispose();

        Assert.False(reads.IsBeingRead(taken.Id));
    }

    [Fact(DisplayName = "a recording that ended short of its window with a file is taken as well, and one whose file was left behind by an erasure is not")]
    public async Task ATruncatedRecordingIsTakenAndOneLeftBehindIsNot()
    {
        Recording truncated = await EndedAsync(Began, TimeSpan.FromMinutes(20), RecordingOutcome.Truncated);
        Recording leftBehind = await EndedAsync(Began.AddHours(1), TimeSpan.FromMinutes(20));
        await using (AsyncServiceScope erasing = container.CreateAsyncScope())
        {
            Recording loaded = await Context(erasing).FindAsync<Recording>([leftBehind.Id], Cancel)
                ?? throw new InvalidOperationException("The recording that was just written is not there.");
            loaded.Erased(RecordingErasure.Refused(ErasureFault.FileLeftBehind, "the file could not be removed", 1), Began.AddHours(2));
            await Context(erasing).SaveChangesAsync(Cancel);
        }

        Assert.Equal(tree.Under(truncated.FileName.Value), (await NewestAsync())?.Path);
    }

    [Fact(DisplayName = "a machine whose newest recordings are all gone from the disk has no sample")]
    public async Task AMachineWhoseNewestRecordingsAreGoneHasNoSample()
    {
        foreach (int hour in Enumerable.Range(0, EncodeQualitySamples.MostLookedAt))
        {
            await EndedAsync(Began.AddHours(hour), TimeSpan.FromMinutes(30), onDisk: false);
        }

        Assert.Null(await NewestAsync());
    }

    private async Task<EncodeQualitySource?> NewestAsync()
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await reading.ServiceProvider.GetRequiredService<EncodeQualitySamples>().NewestAsync(Cancel);
    }

    private async Task<Recording> EndedAsync(
        DateTime began,
        TimeSpan written,
        RecordingOutcome outcome = RecordingOutcome.Complete,
        bool onDisk = true,
        OutputRoot? root = null)
    {
        Recording recording = await BegunAsync(began, root ?? Shelf);

        await using AsyncServiceScope context = container.CreateAsyncScope();
        Recording loaded = await Context(context).FindAsync<Recording>([recording.Id], Cancel)
            ?? throw new InvalidOperationException("The recording that was just written is not there.");

        loaded.Wrote(written);
        loaded.Abort(began.AddMinutes(30));

        if (outcome is not RecordingOutcome.Complete)
        {
            loaded.Note(new OutcomeDetail(RecordingFault.ShortOfTheWindow, null, "the supply stopped before the window did", began.AddMinutes(30)));
        }

        loaded.Settle(outcome, outcome is RecordingOutcome.Failed ? 0 : 1_200_000, began.AddMinutes(30));
        await Context(context).SaveChangesAsync(Cancel);

        if (onDisk)
        {
            tree.Holding(loaded.FileName.Value, 16);
        }

        return loaded;
    }

    private async Task<Recording> BegunAsync(DateTime began, OutputRoot root)
    {
        RecordingId id = RecordingId.New();
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(32736), new ServiceId(1024), new EventId(7101), began),
            root,
            RecordingFileName.For(id, ".m2ts"),
            began,
            began.AddMinutes(30),
            new ProgrammeSnapshot(
                "A programme",
                string.Empty,
                string.Empty,
                [],
                began,
                AudioMode.Undetermined,
                ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            began,
            null,
            true);

        await using AsyncServiceScope context = container.CreateAsyncScope();
        Context(context).Add(recording);
        await Context(context).SaveChangesAsync(Cancel);
        recorded.Add(id);

        return recording;
    }

    private static CarinaDbContext Context(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
}
