using Carina.Domain.Driver;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public sealed record StorageMonitorSettings
{
    public static readonly StorageMonitorSettings Default = new(TimeSpan.FromMinutes(1));

    public StorageMonitorSettings(TimeSpan restBetweenReads)
    {
        if (restBetweenReads <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(restBetweenReads),
                restBetweenReads,
                "Asking a root whether it takes a file makes the driver write one, so an answer is held for a while "
                + "rather than asked for again.");
        }

        RestBetweenReads = restBetweenReads;
    }

    public TimeSpan RestBetweenReads { get; }
}

public sealed class StorageMonitor(
    IDriverClient client,
    TimeProvider timeProvider,
    StorageMonitorSettings settings)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    private DriverCall<IReadOnlyList<StorageRootDto>>? held;

    private DateTimeOffset heldAt;

    private volatile IReadOnlyList<StorageRootDto> lastMeasured = [];

    public IReadOnlyList<StorageRootDto> LastMeasured => lastMeasured;

    public Task<DriverCall<IReadOnlyList<StorageRootDto>>> ReadAsync(CancellationToken cancellationToken)
        => ReadNoOlderThanAsync(settings.RestBetweenReads, cancellationToken);

    public async Task<DriverCall<IReadOnlyList<StorageRootDto>>> ReadNoOlderThanAsync(
        TimeSpan age,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);

        try
        {
            DateTimeOffset now = timeProvider.GetUtcNow();

            if (held is { } answer && now - heldAt < age)
            {
                return answer;
            }

            DriverCall<IReadOnlyList<StorageRootDto>> fresh = await client.GetStorageAsync(cancellationToken);

            held = fresh;
            heldAt = now;

            if (fresh.TryGetValue(out IReadOnlyList<StorageRootDto>? roots))
            {
                lastMeasured = Measured(roots, lastMeasured);
            }

            return fresh;
        }
        finally
        {
            gate.Release();
        }
    }

    private static IReadOnlyList<StorageRootDto> Measured(
        IReadOnlyList<StorageRootDto> answered,
        IReadOnlyList<StorageRootDto> before)
    {
        List<StorageRootDto> measured = [.. answered.Where(root => root.TotalBytes > 0)];

        return
        [
            .. measured,
            .. before.Where(root => StorageRoots.Find(measured, root.Name) is null),
        ];
    }
}
