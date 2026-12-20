using Carina.Domain.Encodings;

namespace Carina.TestSupport;

public sealed class HeldEncodePace : IEncodePaceReader
{
    public List<EncodeWaitingLength> Waiting { get; } = [];

    public List<EncodeFinishedPace> Finished { get; } = [];

    public DateTime? AskedSince { get; private set; }

    public EncodeProfileId? AskedFor { get; private set; }

    public Task<EncodePace> ReadAsync(DateTime finishedSince, EncodeProfileId? madeWith, CancellationToken cancellationToken)
    {
        AskedSince = finishedSince;
        AskedFor = madeWith;

        return Task.FromResult(new EncodePace([.. Waiting], madeWith is null ? [] : [.. Finished]));
    }
}
