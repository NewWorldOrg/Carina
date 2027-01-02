using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SpeechModelFileTests
{
    private const string Hash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

    private static readonly Uri Source = new("https://models.example/model.bin");

    [Theory(DisplayName = "a file is named by a name alone, never by a way to another folder")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../model.bin")]
    [InlineData("/model.bin")]
    [InlineData("folder/model.bin")]
    public void AFileIsNamedByANameAlone(string name)
        => Assert.ThrowsAny<ArgumentException>(() => new SpeechModelFile(name, Source, Hash, 1));

    [Theory(DisplayName = "a file says its SHA-256 in sixty-four small hexadecimal digits")]
    [InlineData("")]
    [InlineData("9f86d081")]
    [InlineData("9F86D081884C7D659A2FEAA0C55AD015A3BF4F1B2B0B822CD15D6C15B0F00A08")]
    [InlineData("zf86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08")]
    public void AFileSaysItsHashInSmallHexadecimalDigits(string hash)
        => Assert.ThrowsAny<ArgumentException>(() => new SpeechModelFile("model.bin", Source, hash, 1));

    [Theory(DisplayName = "a file holds at least one byte")]
    [InlineData(0)]
    [InlineData(-1)]
    public void AFileHoldsAtLeastOneByte(long bytes)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new SpeechModelFile("model.bin", Source, Hash, bytes));

    [Theory(DisplayName = "a file is fetched from an address on the web")]
    [InlineData("model.bin", UriKind.Relative)]
    [InlineData("file:///srv/model.bin", UriKind.Absolute)]
    public void AFileIsFetchedFromTheWeb(string source, UriKind kind)
        => Assert.Throws<ArgumentException>(() => new SpeechModelFile("model.bin", new Uri(source, kind), Hash, 1));
}
