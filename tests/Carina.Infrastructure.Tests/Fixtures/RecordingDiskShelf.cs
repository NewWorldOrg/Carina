using Carina.Domain.Base;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Fixtures;

internal sealed class RecordingDiskShelf : IAsyncDisposable
{
    public const string DisksFolder = "/srv/made-up/disks";

    private readonly ServiceProvider provider;

    public RecordingDiskShelf()
    {
        provider = new ServiceCollection()
            .AddSingleton<IRecordingDiskRepository>(Table)
            .AddSingleton<IAtomicWrite, UnguardedWrites>()
            .AddSingleton<TimeProvider>(Clock)
            .AddScoped<RecordingDiskDomainService>()
            .BuildServiceProvider();
    }

    public HeldRecordingDisks Table { get; } = new();

    public WoundClock Clock { get; } = new(new DateTimeOffset(2026, 9, 2, 9, 0, 0, TimeSpan.Zero));

    public static StorageRootDto Configured(string name)
        => new() { Name = name, FreeBytes = 10, TotalBytes = 20, Writable = true };

    public static StorageRootDto Found(string name, string folder)
        => new() { Name = name, Folder = folder, FreeBytes = 5, TotalBytes = 9, Writable = true };

    public static RecordingDisk Row(string name, string? folder, bool inUse = false)
        => RecordingDisk.Rehydrate(
            new OutputRoot(name),
            folder is null ? null : new DiskFolder(folder),
            inUse,
            false,
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc));

    public static (string Name, string? Folder, bool InUse) Read(RecordingDisk disk)
        => (disk.Name.Value, disk.Folder?.Value, disk.InUse);

    public KnownRecordingDisks Keeper(params string[] configured)
        => new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new IntegritySettings
            {
                OutputRoots = [.. configured.Select(name => new StorageRootPath(new OutputRoot(name), $"/srv/made-up/{name}"))],
            },
            Clock,
            NullLogger<KnownRecordingDisks>.Instance);

    public ValueTask DisposeAsync() => provider.DisposeAsync();
}
