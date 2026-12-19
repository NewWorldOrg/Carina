using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Encodings;

public sealed class EncodeQualityInHand
{
    private readonly Lock turn = new();

    private EncodeQualityCase? measuring;

    private OutputRoot? under;

    public EncodeQualityCase? Measuring
    {
        get
        {
            lock (turn)
            {
                return measuring;
            }
        }
    }

    public IReadOnlyList<DeclaredFile> Declared
    {
        get
        {
            lock (turn)
            {
                return under is { } root ? [.. EncodeFileName.OfAMeasurement.Select(name => new DeclaredFile(root, name.Value))] : [];
            }
        }
    }

    public bool Begin(EncodeQualityCase measured, OutputRoot root)
    {
        ArgumentNullException.ThrowIfNull(measured);
        ArgumentNullException.ThrowIfNull(root);

        lock (turn)
        {
            if (measuring is not null)
            {
                return false;
            }

            measuring = measured;
            under = root;

            return true;
        }
    }

    public void End()
    {
        lock (turn)
        {
            measuring = null;
            under = null;
        }
    }
}
