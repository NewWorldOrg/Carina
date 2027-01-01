using System.Data.Common;

using Carina.Domain.Driver;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public sealed class KnownRecordingDisks(
    IServiceScopeFactory scopes,
    IntegritySettings configured,
    TimeProvider timeProvider,
    ILogger<KnownRecordingDisks> logger) : IDiskAnswerHook, IHostedService
{
    private readonly SemaphoreSlim gate = new(1, 1);

    private volatile IReadOnlyList<RecordingDisk>? held;

    public IReadOnlyList<RecordingDisk> Held => held ?? [];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);

        try
        {
            await ReadAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StorageAnsweredAsync(IReadOnlyList<StorageRootDto> answered, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answered);

        return AbsorbAsync(DiskSightings.In(answered), cancellationToken);
    }

    public Task DisksAnsweredAsync(IReadOnlyList<StorageDiskDto> answered, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answered);

        return AbsorbAsync(DiskSightings.In(answered), cancellationToken);
    }

    public async Task ReadAgainAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);

        try
        {
            held = null;
            await ReadAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task AbsorbAsync(IReadOnlyList<DiskSighting> answered, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<DiskSighting> seen = [.. answered.Where(sighting => !IsConfigured(sighting.Name))];

        if (seen.Count is 0)
        {
            return;
        }

        await gate.WaitAsync(cancellationToken);

        try
        {
            if (await ReadAsync(cancellationToken) is not { } rows
                || RecordingDiskReconciliation.Of(rows, seen, timeProvider.GetUtcNow().UtcDateTime).WritesNothing)
            {
                return;
            }

            await WriteAsync(seen, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<IReadOnlyList<RecordingDisk>?> ReadAsync(CancellationToken cancellationToken)
    {
        if (held is { } known)
        {
            return known;
        }

        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();

            held = await scope.ServiceProvider
                .GetRequiredService<IRecordingDiskRepository>()
                .ListAsync(cancellationToken);
        }
        catch (Exception failure) when (IsOfTheDatabase(failure))
        {
            logger.LogWarning(
                failure,
                "The disks recordings are kept on could not be read from the database, so a disk the driver found "
                + "is not known by its name until they can.");
        }

        return held;
    }

    private async Task WriteAsync(IReadOnlyList<DiskSighting> seen, CancellationToken cancellationToken)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();

            held = await scope.ServiceProvider
                .GetRequiredService<RecordingDiskDomainService>()
                .AbsorbAsync(seen, cancellationToken);

            logger.LogInformation(
                "The driver named {Count} disk(s) where the table had them otherwise, and the table now holds {Disks}.",
                seen.Count,
                string.Join(", ", Held.Select(disk => $"{disk.Name.Value}={disk.Folder?.Value ?? "(no folder)"}")));
        }
        catch (Exception failure) when (IsOfTheDatabase(failure))
        {
            logger.LogWarning(
                failure,
                "What the driver said of its disks could not be written to the database; the table is left as it "
                + "was and the next answer is written instead.");
        }
    }

    private bool IsConfigured(OutputRoot name) => configured.OutputRoots.Any(root => root.Root.Equals(name));

    private static bool IsOfTheDatabase(Exception failure)
        => failure is DbException or DbUpdateException or InvalidOperationException { InnerException: DbException };
}
