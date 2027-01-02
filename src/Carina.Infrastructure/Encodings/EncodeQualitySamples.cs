using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Encodings;

public sealed record EncodeQualitySource(string Path, ServiceId Service) : IDisposable
{
    private readonly IDisposable? reading;

    public EncodeQualitySource(string path, ServiceId service, IDisposable reading)
        : this(path, service)
    {
        this.reading = reading;
    }

    public bool Equals(EncodeQualitySource? other)
        => other is not null && string.Equals(Path, other.Path, StringComparison.Ordinal) && Service.Equals(other.Service);

    public override int GetHashCode() => HashCode.Combine(Path, Service);

    public void Dispose() => reading?.Dispose();
}

public interface IEncodeQualitySamples
{
    Task<EncodeQualitySource?> NewestAsync(CancellationToken cancellationToken);
}

public sealed class EncodeQualitySamples(CarinaDbContext context, EncodePlaces places) : IEncodeQualitySamples
{
    public const int MostLookedAt = 8;

    public async Task<EncodeQualitySource?> NewestAsync(CancellationToken cancellationToken)
    {
        RecordingOutcome[] subject = [.. EncodeAutoRun.Subject];
        long longEnough = (long)FfmpegQualityInvocation.ShortestSource.TotalMilliseconds;

        List<Recording> newest = await context.Set<Recording>()
            .AsNoTracking()
            .Where(recording => recording.Outcome != null && subject.Contains(recording.Outcome.Value))
            .Where(recording => recording.LeftBehindAt == null)
            .Where(recording => recording.WrittenDurationMs >= longEnough)
            .OrderByDescending(recording => recording.StoppedAtActual)
            .ThenByDescending(recording => recording.Id)
            .Take(MostLookedAt)
            .ToListAsync(cancellationToken);

        return newest.Select(Located).FirstOrDefault(source => source is not null);
    }

    private EncodeQualitySource? Located(Recording recording)
    {
        RecordingRead reading = places.Reads.Begin(recording.Id, recording.OutputRoot);
        string? path = places.WhereTheRecordingIs(reading.Root) is { } mounted
            ? Path.Combine(mounted, recording.FileName.Value)
            : null;

        if (path is not null && File.Exists(path))
        {
            return new EncodeQualitySource(path, recording.ServiceId, reading);
        }

        reading.Dispose();

        return null;
    }
}
