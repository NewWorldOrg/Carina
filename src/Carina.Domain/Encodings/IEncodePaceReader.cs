namespace Carina.Domain.Encodings;

public interface IEncodePaceReader
{
    Task<EncodePace> ReadAsync(DateTime finishedSince, EncodeProfileId? madeWith, CancellationToken cancellationToken);
}
