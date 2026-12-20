using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.Encodings;
using Carina.Domain.Events;
using Carina.Domain.Integrity;
using Carina.Domain.Machines;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Streaming;
using Carina.TestSupport;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Encoding;

internal sealed class ScriptedStrays : IStrayProgrammes
{
    public List<RunningProgramme> Stopped { get; } = [];

    public StrayFate Answer { get; set; } = StrayFate.Stopped;

    public StrayStop? Said { get; set; }

    public StrayStop Stop(RunningProgramme written)
    {
        Stopped.Add(written);

        return Said ?? (Answer is StrayFate.CouldNotBeStopped ? StrayStop.Outlasted(TimeSpan.FromSeconds(10)) : StrayStop.Of(Answer));
    }
}

internal sealed class NamedQualityProgramme : Carina.Infrastructure.Encodings.IQualityProgramme
{
    public string Named { get; set; } = "6.1";

    public int Ran { get; private set; }

    public Task<string> VersionAsync(CancellationToken cancellationToken) => Task.FromResult(Named);

    public Task<Carina.Infrastructure.Encodings.QualityProgrammeSaid> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        Ran++;

        return Task.FromResult(new Carina.Infrastructure.Encodings.QualityProgrammeSaid(null, "no programme runs in a feature test", TimeSpan.Zero));
    }
}

internal sealed class AnsweredMachine(MachineCapabilities can) : IMachineCapabilityReader
{
    public Task<MachineCapabilities> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(can);
}

internal sealed class EncodingFeature : IAsyncDisposable
{
    public static readonly MachineCapabilities WithACard = MachineCapabilities.Of(
        CardStanding.Usable,
        [Faculty.EncodeH264OnTheCard, Faculty.EncodeH264OnTheProcessor],
        string.Empty);

    public static readonly DateTime Noon = new(2026, 9, 5, 12, 0, 0, DateTimeKind.Utc);

    public static readonly OutputRoot Primary = new("primary");

    public static readonly OutputRoot Encodes = new("encodes");

    private readonly TestingWebApplicationFactory factory = new();

    private readonly RecordingStore shelf = new();

    public EncodingFeature(EncodeEncoder prefer = EncodeEncoder.Software, MachineCapabilities? can = null, bool holdsARoot = true)
    {
        Settings = new EncodeSettings { OutputRoots = holdsARoot ? [new StorageRootPath(Encodes, shelf.Root)] : [], Prefer = prefer };
        Driver.Roots.Add(new StorageRootDto { Name = Primary.Value, FreeBytes = 900, TotalBytes = 1_000, Writable = true });

        Built = factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton(Settings);
                services.AddSingleton<IDriverClient>(Driver);
                services.AddSingleton<IRecordingDirectory>(Recordings);
                services.AddSingleton<IEncodeJobRepository>(Jobs);
                services.AddSingleton<IAppEventPublisher>(Events);
                services.AddSingleton<IEncodeStandingReader>(Jobs);
                services.AddSingleton<IEncodeProfileRepository>(Profiles);
                services.AddSingleton<IEncodeDestinationRepository>(Destinations);
                services.AddSingleton<IEncodeScratchLedger>(Scratch);
                services.AddSingleton<IEncodeAutoRunRepository>(AutoRun);
                services.AddSingleton<IEncodeQualityMeasurementRepository>(Measurements);
                services.AddSingleton<IEncodePaceReader>(Pace);
                services.AddSingleton<Carina.Infrastructure.Encodings.IQualityProgramme>(Programme);
                services.AddSingleton(MeasuringNow);
                services.AddSingleton<IAtomicWrite, UnguardedWrites>();
                services.AddSingleton(Machine);
                services.AddSingleton<IStrayProgrammes>(Strays);
                services.AddSingleton<Carina.Domain.Streaming.ITranscodeBudget>(Transcoders);
                services.AddSingleton<IMachineCapabilityReader>(new AnsweredMachine(can ?? WithACard));
                services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(Heard);
            }));

        Client = Built.WithTestScheme().CreateClient();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthenticationHandler.SchemeName, "anything");
    }

    public WebApplicationFactory<global::Program> Built { get; }

    public HttpClient Client { get; }

    public RecordedStartup Heard { get; } = new();

    public MovingClock Clock { get; } = new(Noon);

    public TranscodeBudget Transcoders { get; } = new(new Carina.Domain.Streaming.TranscodeBudgetSettings());

    public EncodeSettings Settings { get; }

    public StorageDriver Driver { get; } = new();

    public HeldRecordings Recordings { get; } = new();

    public HeldEncodeJobs Jobs { get; } = new();

    public SilentEvents Events { get; } = new();

    public HeldEncodeProfiles Profiles { get; } = new();

    public HeldEncodeDestinations Destinations { get; } = new();

    public HeldEncodeScratch Scratch { get; } = new();

    public HeldEncodeAutoRun AutoRun { get; } = new();

    public HeldEncodeQualityMeasurements Measurements { get; } = new();

    public HeldEncodePace Pace { get; } = new();

    public NamedQualityProgramme Programme { get; } = new();

    public Carina.Infrastructure.Encodings.EncodeQualityInHand MeasuringNow { get; } = new();

    public EncodeQualityCase OnTheCard()
        => new(Programme.Named, EncodeEncoder.Vaapi, EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.EveryField);

    public EncodeQualityMeasurement Measured(
        int coarsestThatHolds,
        DateTime? at = null,
        double secondsPerMinute = SearchedEncodeQuality.SecondsPerMinute,
        int? cores = null)
    {
        EncodeQualityMeasurement measurement = EncodeQualityMeasurement.Measured(
            OnTheCard(),
            at ?? Noon.AddHours(-2),
            SearchedEncodeQuality.Held(coarsestThatHolds, secondsPerMinute),
            cores);
        Measurements.Measurements.Add(measurement);

        return measurement;
    }

    public MachineSettings Machine { get; } = new() { Cores = 6 };

    public ScriptedStrays Strays { get; } = new();

    public string Shelf => shelf.Root;

    public EncodeProfile Defined(string label = "Viewing")
    {
        EncodeProfile profile = EncodeProfile.Define(
            EncodeProfileId.New(),
            new EncodeLabel(label),
            EncodeCodec.H264,
            EncodeResolution.AsSource,
            Deinterlace.EveryFrame,
            new ConstantRateFactor(22),
            new ConstantQuantiser(24),
            Noon.AddHours(-1));
        Profiles.Profiles.Add(profile);

        return profile;
    }

    public EncodeDestination Placed(EncodeProfile profile, OutputRoot? root = null)
    {
        EncodeDestination destination = EncodeDestination.Define(
            EncodeDestinationId.New(),
            new EncodeLabel("Shelf"),
            root ?? Encodes,
            profile.Id,
            Noon.AddHours(-1));
        Destinations.Destinations.Add(destination);

        return destination;
    }

    public Recording Recorded(RecordingOutcome? outcome = RecordingOutcome.Complete)
    {
        var id = RecordingId.New();
        DateTime started = Noon.AddHours(-3);
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(32736), new ServiceId(1024), new EventId(4001), started),
            Primary,
            RecordingFileName.For(id, ".ts"),
            started,
            started.AddHours(1),
            new ProgrammeSnapshot(
                "A programme",
                "What it is about",
                string.Empty,
                [],
                started,
                AudioMode.Undetermined,
                ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            started,
            new TunerDeviceId("pt3-0"));

        if (outcome is { } ended)
        {
            recording.Wrote(TimeSpan.FromHours(1));
            recording.Abort(started.AddHours(1));

            if (ended is RecordingOutcome.Failed)
            {
                recording.Note(new OutcomeDetail(RecordingFault.DriverLost, null, "the driver went away", started.AddMinutes(30)));
            }

            recording.Settle(ended, ended is RecordingOutcome.Failed ? 0 : 1_000_000, started.AddHours(1));
        }

        Recordings.Recordings.Add(recording);

        return recording;
    }

    public EncodeJob Queued(Recording recording, EncodeProfile profile, EncodeDestination destination)
    {
        EncodeJob job = EncodeJob.Queue(EncodeJobId.New(), recording.Id, profile.Id, destination.Id, destination.OutputRoot, Noon.AddMinutes(-30));
        Jobs.Jobs.Add(job);

        return job;
    }

    public EncodeJob Completed(Recording recording, EncodeProfile profile, EncodeDestination destination)
    {
        EncodeJob job = Queued(recording, profile, destination);
        job.Start(Noon.AddMinutes(-29));
        job.Name(EncodeFileName.Artefact(recording.Id, profile.Id));
        job.Complete(Noon.AddMinutes(-1));

        return job;
    }

    public EncodeJob Failed(Recording recording, EncodeProfile profile, EncodeDestination destination, bool makesItAgain = false)
    {
        EncodeJob job = makesItAgain
            ? EncodeJob.QueueAgain(EncodeJobId.New(), recording.Id, profile.Id, destination.Id, destination.OutputRoot, Noon.AddMinutes(-30))
            : EncodeJob.Queue(EncodeJobId.New(), recording.Id, profile.Id, destination.Id, destination.OutputRoot, Noon.AddMinutes(-30));
        job.Start(Noon.AddMinutes(-20));
        job.Fail(EncodeFailure.SourceMissing, "the recording file is not where the ledger says", Noon.AddMinutes(-10));
        Jobs.Jobs.Add(job);

        return job;
    }

    public HttpClient Anonymous() => Built.WithTestScheme().CreateClient();

    public HttpClient FromElsewhere()
    {
        HttpClient client = Built.WithTestScheme().CreateClient();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthenticationHandler.SchemeName, "anything");
        client.DefaultRequestHeaders.Remove(Microsoft.Net.Http.Headers.HeaderNames.Origin);
        client.DefaultRequestHeaders.Add(Microsoft.Net.Http.Headers.HeaderNames.Origin, "https://elsewhere.example");

        return client;
    }

    public async Task<(HttpStatusCode Status, JsonElement Body)> GetAsync(string path)
    {
        using HttpResponseMessage response = await Client.GetAsync(new Uri(path, UriKind.Relative));

        return await ReadAsync(response);
    }

    public async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(string path, object? body = null, HttpClient? client = null)
    {
        using HttpResponseMessage response = await (client ?? Client).PostAsJsonAsync(new Uri(path, UriKind.Relative), body ?? new { });

        return await ReadAsync(response);
    }

    public async Task<(HttpStatusCode Status, JsonElement Body)> PutAsync(string path, object body)
    {
        using HttpResponseMessage response = await Client.PutAsJsonAsync(new Uri(path, UriKind.Relative), body);

        return await ReadAsync(response);
    }

    public async Task<(HttpStatusCode Status, JsonElement Body)> PatchAsync(string path, object body)
    {
        using HttpResponseMessage response = await Client.PatchAsJsonAsync(new Uri(path, UriKind.Relative), body);

        return await ReadAsync(response);
    }

    public async Task<(HttpStatusCode Status, JsonElement Body)> DeleteAsync(string path)
    {
        using var asking = new HttpRequestMessage(HttpMethod.Delete, new Uri(path, UriKind.Relative));
        using HttpResponseMessage response = await Client.SendAsync(asking);

        return await ReadAsync(response);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await factory.DisposeAsync();
        shelf.Dispose();
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> ReadAsync(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();

        if (!body.StartsWith('{') && !body.StartsWith('['))
        {
            return (response.StatusCode, default);
        }

        using var document = JsonDocument.Parse(body);

        return (response.StatusCode, document.RootElement.Clone());
    }
}
