using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Logs;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Persistence;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Logs;

[Trait("Category", "DbIntegration")]
public sealed class LogSubjectLabelReaderTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Began = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "FR-005: recordings, encode jobs and reservations are labelled with their programmes, and a job with its recording")]
    public async Task SubjectsAreLabelledWithTheirProgrammes()
    {
        Recording recording = await RecordedAsync("Made-up Programme");
        EncodeJob job = await QueuedAsync(recording.Id);
        Reservation reservation = await ReservedAsync("Made-up Reservation");

        LogSubjectLabels read = await ReadAsync([recording.Id], [job.Id], [reservation.Id]);

        Assert.Equal("Made-up Programme", read.Recordings[recording.Id]);
        Assert.Equal(new LogJobRecording(recording.Id, "Made-up Programme"), read.EncodeJobs[job.Id]);
        Assert.Equal("Made-up Reservation", read.Reservations[reservation.Id]);
    }

    [Fact(DisplayName = "FR-005: subjects that are gone are not labelled, and a job whose recording is gone keeps its recording without a programme")]
    public async Task SubjectsThatAreGoneAreNotLabelled()
    {
        RecordingId gone = RecordingId.New();
        EncodeJob orphan = await QueuedAsync(gone);

        LogSubjectLabels read = await ReadAsync([gone], [orphan.Id, EncodeJobId.New()], [ReservationId.New()]);

        Assert.Empty(read.Recordings);
        Assert.Equal(new LogJobRecording(gone, null), Assert.Single(read.EncodeJobs).Value);
        Assert.Empty(read.Reservations);
    }

    [Fact(DisplayName = "FR-005: asking for no subject reads nothing")]
    public async Task AskingForNoSubjectReadsNothing()
    {
        LogSubjectLabels read = await ReadAsync([], [], []);

        Assert.Equal((0, 0, 0), (read.Recordings.Count, read.EncodeJobs.Count, read.Reservations.Count));
    }

    private async Task<LogSubjectLabels> ReadAsync(RecordingId[] recordings, EncodeJobId[] jobs, ReservationId[] reservations)
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await reading.ServiceProvider.GetRequiredService<ILogSubjectLabelReader>()
            .ReadAsync(recordings, jobs, reservations, Cancel);
    }

    private async Task<Recording> RecordedAsync(string name)
    {
        RecordingId id = RecordingId.New();
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(32736), new ServiceId(1024), new EventId(7101), Began),
            new OutputRoot("primary"),
            RecordingFileName.For(id, ".m2ts"),
            Began,
            Began.AddMinutes(30),
            Snapshot(name),
            null,
            BroadcastGroupRole.Standalone,
            Began,
            null,
            true);

        await SavedAsync(recording);

        return recording;
    }

    private async Task<Reservation> ReservedAsync(string name)
    {
        Reservation reservation = Reservation.Plan(
            ReservationId.New(),
            new ProgrammeRef(new NetworkId(32736), new ServiceId(1024), new EventId(7102), Began),
            null,
            Priority.Default,
            Began,
            Began.AddHours(1),
            true,
            Margin.None,
            Margin.None,
            Snapshot(name),
            null,
            BroadcastGroupRole.Standalone,
            Began);

        await SavedAsync(reservation);

        return reservation;
    }

    private async Task<EncodeJob> QueuedAsync(RecordingId recording)
    {
        EncodeProfile profile = EncodeProfile.Define(
            EncodeProfileId.New(),
            new EncodeLabel("Viewing"),
            EncodeCodec.H264,
            EncodeResolution.Hd,
            Deinterlace.EveryFrame,
            new ConstantRateFactor(22),
            new ConstantQuantiser(25),
            Began);
        EncodeDestination destination = EncodeDestination.Define(
            EncodeDestinationId.New(),
            new EncodeLabel("Shelf"),
            new OutputRoot("encodes"),
            profile.Id,
            Began);
        EncodeJob job = EncodeJob.Queue(EncodeJobId.New(), recording, profile.Id, destination.Id, destination.OutputRoot, Began);

        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await writing.ServiceProvider.GetRequiredService<IEncodeProfileRepository>().AddAsync(profile, Cancel);
        await writing.ServiceProvider.GetRequiredService<IEncodeDestinationRepository>().AddAsync(destination, Cancel);
        await writing.ServiceProvider.GetRequiredService<IEncodeJobRepository>().AddAsync(job, Cancel);

        return job;
    }

    private async Task SavedAsync(object row)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        CarinaDbContext context = writing.ServiceProvider.GetRequiredService<CarinaDbContext>();
        context.Add(row);
        await context.SaveChangesAsync(Cancel);
    }

    private static ProgrammeSnapshot Snapshot(string name)
        => new(name, string.Empty, string.Empty, [], Began, AudioMode.Undetermined, ProgrammeSnapshot.SoundsUnannounced);
}
