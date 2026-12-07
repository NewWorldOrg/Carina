using Carina.Domain.Driver;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Encodings;

public sealed class OutputRootDeclarations(
    StorageMonitor driver,
    EncodeSettings settings,
    IRenameProbe probe,
    ILogger<OutputRootDeclarations> logger)
{
    private string shadowedTold = string.Empty;
    public async Task<DriverCall<IReadOnlyList<StorageRootDto>>> ReadAsync(CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<StorageRootDto>> answer = await driver.ReadAsync(cancellationToken);

        if (!answer.TryGetValue(out IReadOnlyList<StorageRootDto>? declared))
        {
            return answer;
        }

        DeclaredOutputRoots merged = EncodeRootDeclarations.Merged(declared, [.. settings.OutputRoots.Select(Measured)]);

        Tell(merged.Shadowed);

        return DriverCall<IReadOnlyList<StorageRootDto>>.Reached(merged.Declared);
    }

    private void Tell(IReadOnlyList<string> shadowed)
    {
        string standing = string.Join('\n', shadowed.Order(StringComparer.Ordinal));
        string told = Interlocked.Exchange(ref shadowedTold, standing);
        bool news = !string.Equals(told, standing, StringComparison.Ordinal);

        foreach (string root in shadowed)
        {
            logger.Log(
                news ? LogLevel.Warning : LogLevel.Debug,
                "Encode root {Root} has the name of a root the driver declares, so it is left out of the declared set and nothing can be encoded into it.",
                root);
        }

        if (news && shadowed.Count is 0)
        {
            logger.LogInformation("No encode root has the name of a root the driver declares any more.");
        }
    }

    private StorageRootDto Measured(StorageRootPath held)
    {
        try
        {
            var room = new DriveInfo(held.Path);

            return new StorageRootDto
            {
                Name = held.Root.Value,
                FreeBytes = room.AvailableFreeSpace,
                TotalBytes = room.TotalSize,
                Writable = probe.Probe(held.Path, held.Path).IsARename,
            };
        }
        catch (Exception unmeasured) when (unmeasured is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new StorageRootDto { Name = held.Root.Value };
        }
    }
}
