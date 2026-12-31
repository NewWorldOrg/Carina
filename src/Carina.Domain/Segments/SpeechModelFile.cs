namespace Carina.Domain.Segments;

public sealed record SpeechModelFile
{
    private const int HashDigits = 64;

    public SpeechModelFile(string name, Uri source, string sha256, long bytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sha256);
        ArgumentOutOfRangeException.ThrowIfLessThan(bytes, 1);

        if (name is "." or ".." || name.Contains('/', StringComparison.Ordinal))
        {
            throw new ArgumentException("A file of a speech model is named by a name alone, never by a way to another folder.", nameof(name));
        }

        if (!source.IsAbsoluteUri || (source.Scheme != Uri.UriSchemeHttps && source.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("A file of a speech model is fetched from an address on the web.", nameof(source));
        }

        if (sha256.Length != HashDigits || !sha256.All(char.IsAsciiHexDigitLower))
        {
            throw new ArgumentException("A SHA-256 is written in sixty-four small hexadecimal digits.", nameof(sha256));
        }

        Name = name;
        Source = source;
        Sha256 = sha256;
        Bytes = bytes;
    }

    public string Name { get; }

    public Uri Source { get; }

    public string Sha256 { get; }

    public long Bytes { get; }
}
