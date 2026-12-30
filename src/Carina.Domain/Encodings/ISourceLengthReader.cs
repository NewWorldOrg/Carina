namespace Carina.Domain.Encodings;

public interface ISourceLengthReader
{
    Task<SourceLengthReading> ReadAsync(string source, bool onlyWhatArrivedWhole, CancellationToken cancellationToken);
}
