using Carina.Domain.Segments;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

internal sealed class RoomOnTheDisk : IFreeSpaceReader
{
    public long? Free { get; set; } = long.MaxValue;

    public Action? OnAsking { get; set; }

    public long? FreeBytes(string directory)
    {
        long? now = Free;

        OnAsking?.Invoke();

        return now;
    }
}

internal sealed class SettingsReadInBetween : ISegmentSettingsRepository
{
    public HeldSegmentSettings Held { get; } = new();

    public Func<int, Task>? AfterReading { get; set; }

    public int Reads => Held.Reads;

    public Task TakeTurnAsync(CancellationToken cancellationToken) => Held.TakeTurnAsync(cancellationToken);

    public async Task<SegmentSettings?> ReadAsync(CancellationToken cancellationToken)
    {
        SegmentSettings? read = await Held.ReadAsync(cancellationToken);

        if (AfterReading is { } meanwhile)
        {
            await meanwhile(Held.Reads);
        }

        return read;
    }

    public Task SaveAsync(SegmentSettings settings, CancellationToken cancellationToken) => Held.SaveAsync(settings, cancellationToken);
}

internal sealed class SpeechModelRun(SpeechModelHarness harness, ServiceProvider services) : IAsyncDisposable
{
    public SpeechModelJob Job { get; } = ActivatorUtilities.CreateInstance<SpeechModelJob>(services);

    public SpeechModelBoard Board => services.GetRequiredService<SpeechModelBoard>();

    public string? InUse => Board.InUse is { } inUse ? inUse.IsChosen ? inUse.Model.Id.Value : $"{inUse.Model.Id.Value} meanwhile" : null;

    public Task<bool> LookAsync() => Job.LookAsync(CancellationToken.None).WaitAsync(Eventually.Patience);

    public SpeechModelStanding Of(string id) => Assert.Single(Board.Read(), standing => standing.Model.Id.Value == id);

    public SpeechModelState[] States => [.. Board.Read().Select(standing => standing.State)];

    public async Task SettleAsync()
    {
        while (await LookAsync())
        {
            await Task.Yield();
        }
    }

    public void Tell() => services.GetRequiredService<ChosenAtOnce>().Tell();

    public SpeechModelStanding Ask(string id) => Board.Ask(harness.Model(id));

    public SpeechModelStanding CallOff(string id) => Board.CallOff(harness.Model(id));

    public SpeechModelRefusal? Delete(string id) => Board.Delete(harness.Model(id));

    public async Task ChooseAsync(string id)
    {
        await harness.ChooseAsync(id);
        Tell();
    }

    public async ValueTask DisposeAsync()
    {
        Job.Dispose();
        await services.DisposeAsync();
    }
}

internal sealed class SpeechModelHarness : IAsyncDisposable
{
    private readonly TempTree tree = new();

    public SpeechModelHarness(params string[] parts)
        => Models = new SpeechModels([.. Ids.Select(id => MadeUpSpeechModels.Of(id, from: Server.Address, parts: parts))]);

    public static IReadOnlyList<string> Ids { get; } = ["first", "second", "third"];

    public ModelServer Server { get; } = new();

    public SettingsReadInBetween Settings { get; } = new();

    public HandTurnedClock Clock { get; } = new();

    public RoomOnTheDisk Room { get; } = new();

    public KeptLines<SpeechModelJob> Log { get; } = new();

    public KeptLines<SpeechModelFolder> FolderLog { get; } = new();

    public SpeechModels Models { get; init; }

    public string Folder { get; set; } = "models";

    public string Path => tree.Under(Folder);

    public string[] Files => Directory.Exists(Path) ? [.. Directory.EnumerateFiles(Path).Select(file => System.IO.Path.GetFileName(file)).Order(StringComparer.Ordinal)] : [];

    public string[] Asked => [.. Server.Asked.Select(asked => asked.Path.TrimStart('/'))];

    public SpeechModelRun Start()
        => new(
            this,
            new ServiceCollection()
                .AddSingleton<ISegmentSettingsRepository>(Settings)
                .AddSingleton(Models)
                .AddSingleton(new WordsHearingSettings { Models = Path })
                .AddSingleton(SpeechModelDownloadSettings.Default)
                .AddSingleton<TimeProvider>(Clock)
                .AddSingleton<IFreeSpaceReader>(Room)
                .AddSingleton<SpeechModelFolder>()
                .AddSingleton<SpeechModelFetcher>()
                .AddSingleton<SpeechModelBoard>()
                .AddSingleton<ChosenAtOnce>()
                .AddSingleton<Microsoft.Extensions.Logging.ILogger<SpeechModelJob>>(Log)
                .AddSingleton<Microsoft.Extensions.Logging.ILogger<SpeechModelFolder>>(FolderLog)
                .BuildServiceProvider());

    public SpeechModel Model(string id) => Models.Find(new SpeechModelId(id))!;

    public async Task ChooseAsync(string id)
    {
        SegmentSettingsStanding standing = SegmentSettingsStanding.Over(await Settings.Held.ReadAsync(CancellationToken.None));

        if (standing.Choose(new SpeechModelId(id), Models) is { } chosen)
        {
            await Settings.Held.SaveAsync(chosen, CancellationToken.None);
        }
    }

    public SpeechModelHarness Holding(string name, int? firstBytes = null, TimeSpan? ago = null)
    {
        byte[] content = MadeUpSpeechModels.Content(name.Replace(SpeechModelFolder.PartExtension, string.Empty, StringComparison.Ordinal));

        tree.Holding($"{Folder}/{name}", content[..(firstBytes ?? content.Length)]);
        File.SetLastWriteTimeUtc(tree.Under(Folder, name), Clock.GetUtcNow().UtcDateTime - (ago ?? TimeSpan.FromHours(1)));

        return this;
    }

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        tree.Dispose();
    }
}
