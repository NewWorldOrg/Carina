using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Carina.Domain.Base;
using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Encodings;
using Carina.Domain.Events;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Recordings;
using Carina.TestSupport;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Puppis.Contracts;

namespace Carina.Api.Tests.Support;

internal sealed class StorageDiskFeature : IAsyncDisposable
{
    public const long Terabyte = 1_000_000_000_000L;

    public const string ShelfFolder = "shelf-a";

    public const string AtticFolder = "attic-b";

    public static readonly DateTime Noon = new(2026, 9, 2, 12, 0, 0, DateTimeKind.Utc);

    public static readonly OutputRoot Primary = new("primary");

    public static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    public static readonly OutputRoot Attic = new("attic-b-11223344");

    private readonly TestingWebApplicationFactory factory = new();

    private readonly WebApplicationFactory<Program> built;

    public StorageDiskFeature()
    {
        Status.Current = Hello(DriverCapabilities.Recording, DriverCapabilities.RecordingDisks);
        Driver.Roots = [Room(Primary, 400 * Terabyte)];
        Driver.Disks = [];

        built = factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton(new IntegritySettings
                {
                    OutputRoots = [new StorageRootPath(Primary, "/made-up/recordings")],
                });
                services.AddSingleton<IDriverClient>(Driver);
                services.AddSingleton<IRecordingDiskDriver>(Driver);
                services.AddSingleton<IDriverStatusReader>(Status);
                services.AddSingleton<IRecordingDiskRepository>(Disks);
                services.AddSingleton<IRecordingMoveRepository>(Moves);
                services.AddSingleton<IRecordingRepository>(Recordings);
                services.AddSingleton<IRecordingDisposals>(Disposals);
                services.AddSingleton<IRecordingEncodes>(Encodes);
                services.AddSingleton<IReservationRecordingContract>(Reservations);
                services.AddSingleton<IDiskFolderSight>(Sight);
                services.AddSingleton<IAtomicWrite, UnguardedWrites>();
                services.AddSingleton<IAppEventPublisher>(Events);
            }))
            .WithTestScheme();

        Client = built.CreateClient();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            TestAuthenticationHandler.SchemeName,
            "anything");
    }

    public HttpClient Client { get; }

    public MovingClock Clock { get; } = new(Noon);

    public RecordingDriver Driver { get; } = new();

    public HeldDriverObservation Status { get; } = new();

    public HeldRecordingDisks Disks { get; } = new();

    public HeldRecordingMoves Moves { get; } = new();

    public ShelvedRecordings Recordings { get; } = new();

    public RecordingDisposals Disposals { get; } = new();

    public HeldRecordingEncodes Encodes { get; } = new();

    public HeldReservationTicks Reservations { get; } = new();

    public HeldDiskFolderSight Sight { get; } = new();

    public SilentEvents Events { get; } = new();

    public static StorageRootDto Room(OutputRoot name, long free, string? folder = null, bool writable = true)
        => new() { Name = name.Value, Folder = folder, FreeBytes = free, TotalBytes = 800 * Terabyte, Writable = writable };

    public static StorageDiskDto Disk(string folder, long free, OutputRoot? name = null, string? problem = null)
        => new() { Folder = folder, FreeBytes = free, TotalBytes = 800 * Terabyte, Name = name?.Value, Problem = problem };

    public static RecordingDisk Row(OutputRoot name, string? folder, bool inUse, bool isFixed = false)
        => RecordingDisk.Rehydrate(name, folder is null ? null : new DiskFolder(folder), inUse, isFixed, Noon.AddDays(-1));

    public static MoveCandidate Recorded(OutputRoot disk, long bytes)
        => new(RecordingId.New(), disk, bytes, false, Noon.AddDays(-2), Noon.AddDays(-2).AddHours(1));

    public void ADriverFromBeforeDisksWereFound() => Status.Current = Hello(DriverCapabilities.Recording);

    public void TheDriverDoesNotAnswer()
    {
        Driver.StorageSays = DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("The socket was not there.");
        Driver.DisksSay = DriverCall<IReadOnlyList<StorageDiskDto>>.Unreachable("The socket was not there.");
        Clock.Now += TimeSpan.FromMinutes(5);
    }

    public void TheDriverRefuses()
    {
        Driver.StorageSays = DriverCall<IReadOnlyList<StorageRootDto>>.Refused(
            new DriverProblem("draining", ["The driver is shutting down."]));
        Clock.Now += TimeSpan.FromMinutes(5);
    }

    public async Task TheShelfIsInUseAsync(long free = 700 * Terabyte)
    {
        Disks.Hold(Row(Shelf, ShelfFolder, inUse: true));
        Driver.Roots = [.. Driver.Roots!, Room(Shelf, free, ShelfFolder)];
        Driver.Disks = [.. Driver.Disks!, Disk(ShelfFolder, free, Shelf)];
        await TheTableIsReadAsync();
    }

    public void TheDriverPreparesTheShelf(long free = 700 * Terabyte, string? problem = null)
    {
        Driver.Disks = [Disk(ShelfFolder, free)];
        Driver.Prepares = folder =>
        {
            Driver.Disks = [Disk(folder, free, Shelf, problem)];
            Driver.Roots = [Room(Primary, 400 * Terabyte), Room(Shelf, free, folder)];

            return DriverCall<StorageDiskDto>.Reached(Disk(folder, free, Shelf, problem));
        };
    }

    public void TheDriverRefusesToPrepare(string title)
        => Driver.Prepares = _ => DriverCall<StorageDiskDto>.Refused(new DriverProblem(title, ["The driver said no."]));

    public void Later() => Clock.Now += TimeSpan.FromSeconds(10);

    public Task TheTableIsReadAsync()
        => built.Services.GetRequiredService<KnownRecordingDisks>().ReadAgainAsync(CancellationToken.None);

    public HttpClient Anonymous() => built.CreateClient();

    public Task<(HttpStatusCode Status, JsonElement Body)> GetAsync(string path)
        => SendAsync(HttpMethod.Get, path);

    public async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
        HttpMethod method,
        string path,
        object? body = null,
        HttpClient? client = null)
    {
        using HttpRequestMessage asking = new(method, new Uri(path, UriKind.Relative));

        if (body is not null)
        {
            asking.Content = JsonContent.Create(body);
        }

        using HttpResponseMessage response = await (client ?? Client).SendAsync(asking);
        string text = await response.Content.ReadAsStringAsync();

        if (!text.StartsWith('{'))
        {
            return (response.StatusCode, default);
        }

        using JsonDocument document = JsonDocument.Parse(text);

        return (response.StatusCode, document.RootElement.Clone());
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await factory.DisposeAsync();
    }

    private static DriverObservation Hello(params string[] capabilities)
        => DriverObservation.Of(new DriverHello(DriverProtocol.Version, "made-up-instance", capabilities), []);
}

internal static class StorageAnswers
{
    public static string? Refusal(this JsonElement body)
        => body.GetProperty("data").ValueKind is JsonValueKind.Object
            ? body.GetProperty("data").GetProperty("refusal").GetString()
            : null;

    public static JsonElement Data(this JsonElement body) => body.GetProperty("data");

    public static string? Text(this JsonElement element, string name)
        => element.GetProperty(name).ValueKind is JsonValueKind.Null ? null : element.GetProperty(name).GetString();
}
