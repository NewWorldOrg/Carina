using Carina.Domain.Encodings;
using Carina.Domain.Recordings;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Encodings;

public sealed class EncodeQualityRoom(EncodePlaces places, ILogger<EncodeQualityRoom> logger)
{
    public string? Of(OutputRoot root) => places.WhereTheWorkGoes(root);

    public static string Place(string room, EncodeMeasuringPart part, int sample)
    {
        ArgumentException.ThrowIfNullOrEmpty(room);

        return Path.Combine(room, EncodeFileName.Measuring(part, sample).Value);
    }

    public long Weigh(string path)
    {
        var made = new FileInfo(path);

        return made.Exists ? made.Length : 0;
    }

    public void Discard(string path) => Remove(path);

    public int Sweep()
    {
        int removed = 0;

        foreach (string room in places.Held.Select(places.WhereTheWorkGoes).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            removed += Sweep(room);
        }

        return removed;
    }

    private int Sweep(string room)
        => EncodeFileName.OfAMeasurement
            .Select(name => Path.Combine(room, name.Value))
            .Where(File.Exists)
            .Count(Remove);

    private bool Remove(string left)
    {
        try
        {
            File.Delete(left);

            return true;
        }
        catch (Exception refusal) when (refusal is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                refusal,
                "File {File} that a measurement of encode quality left behind could not be removed; the next sweep tries again.",
                Path.GetFileName(left));

            return false;
        }
    }
}
