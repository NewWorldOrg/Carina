using Carina.Api.Common;

namespace Carina.Api.Tests.Unit.App.Common;

[Trait("Category", "Unit")]
public sealed class PrintableTextTests
{
    [Theory(DisplayName = "what cannot be printed in a line is replaced, what is too long is cut, and nothing at all is said as unsaid")]
    [InlineData("https://elsewhere.example", 120, "https://elsewhere.example")]
    [InlineData("  padded  ", 120, "padded")]
    [InlineData("a line\nbroken\tin two", 120, "a line?broken?in two")]
    [InlineData("café", 120, "caf?")]
    [InlineData("abcdefgh", 3, "abc")]
    [InlineData("", 120, PrintableText.Unsaid)]
    [InlineData("   ", 120, PrintableText.Unsaid)]
    [InlineData(null, 120, PrintableText.Unsaid)]
    public void TextIsMadeSafeToSitInALine(string? said, int longest, string printed)
        => Assert.Equal(printed, PrintableText.Of(said, longest));
}
