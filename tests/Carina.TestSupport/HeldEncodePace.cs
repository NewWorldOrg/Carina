using Carina.Domain.Encodings;

namespace Carina.TestSupport;

public sealed class HeldEncodePace : IEncodePaceReader
{
    public List<EncodeWaitingLength> Waiting { get; } = [];

    public List<EncodeFinishedPace> Finished { get; } = [];

    public DateTime? AskedSince { get; private set; }

    public Task<EncodePace> ReadAsync(DateTime finishedSince, CancellationToken cancellationToken)
    {
        AskedSince = finishedSince;

        return Task.FromResult(new EncodePace([.. Waiting], [.. Finished]));
    }
}
