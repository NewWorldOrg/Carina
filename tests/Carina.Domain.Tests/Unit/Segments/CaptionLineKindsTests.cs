using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class CaptionLineKindsTests
{
    [Fact(DisplayName = "BR-CD-038: the kinds of a caption line keep their numbers, and none is zero")]
    public void TheKindsKeepTheirNumbers()
    {
        Assert.Equal(1, (byte)CaptionLineKind.Nothing);
        Assert.Equal(2, (byte)CaptionLineKind.Words);
        Assert.Equal(3, (byte)CaptionLineKind.SongMark);
        Assert.Equal(4, (byte)CaptionLineKind.Lyrics);
        Assert.Equal(5, (byte)CaptionLineKind.SongMarkAndWords);
        Assert.Equal(5, Enum.GetValues<CaptionLineKind>().Length);
    }

    [Theory(DisplayName = "BR-CD-038: a line with no text, or with nothing but blanks, shows nothing")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("　\n　")]
    public void ALineWithoutTextShowsNothing(string? text) => Assert.Equal(CaptionLineKind.Nothing, CaptionLineKinds.Of(text));

    [Theory(DisplayName = "BR-CD-038: song marks alone, with a wave or without, repeated, spaced out or beside an arrow, are only the song mark")]
    [InlineData("♬〜")]
    [InlineData("♪〜")]
    [InlineData("♬～")]
    [InlineData("♪")]
    [InlineData("♬")]
    [InlineData("♬〜♬〜")]
    [InlineData("♪♪")]
    [InlineData("　♬　〜\n")]
    [InlineData("♬〜➡")]
    [InlineData("⚞♬〜⚟")]
    public void SongMarksAloneAreOnlyTheSongMark(string text) => Assert.Equal(CaptionLineKind.SongMark, CaptionLineKinds.Of(text));

    [Theory(DisplayName = "BR-CD-038: words in brackets right after a song mark, on one row or on two, are only lyrics")]
    [InlineData("♬「架空の歌」")]
    [InlineData("♪『架空の歌』")]
    [InlineData("♬〜「架空の歌」")]
    [InlineData("♬「架空の歌の\n二段目」")]
    [InlineData("♬「架空の歌の」\n♬「二段目」")]
    [InlineData("♬〜\n♬「架空の歌」➡")]
    [InlineData("♬「架空の『歌』」")]
    [InlineData("♬「」")]
    public void BracketedWordsAfterASongMarkAreLyrics(string text) => Assert.Equal(CaptionLineKind.Lyrics, CaptionLineKinds.Of(text));

    [Theory(DisplayName = "BR-CD-038: a song mark with anything else said beside it is the song mark with words")]
    [InlineData("♪〜（拍手）")]
    [InlineData("（拍手）♪〜")]
    [InlineData("（女性）♬「架空の歌」")]
    [InlineData("♬〜\n架空の語り")]
    [InlineData("♬架空の歌")]
    [InlineData("♬「架空の歌")]
    [InlineData("♬「架空の「歌」」")]
    [InlineData("♬「架空の歌」「二段目」")]
    [InlineData("♬〜〜")]
    [InlineData("〜♬")]
    public void ASongMarkBesideWordsIsBoth(string text) => Assert.Equal(CaptionLineKind.SongMarkAndWords, CaptionLineKinds.Of(text));

    [Theory(DisplayName = "BR-CD-038: a line without a song mark is words, brackets, a wave or an arrow alone among them")]
    [InlineData("架空の台詞")]
    [InlineData("「架空の台詞」")]
    [InlineData("（拍手）")]
    [InlineData("〜")]
    [InlineData("➡")]
    [InlineData("⚞ ⚟")]
    public void ALineWithoutASongMarkIsWords(string text) => Assert.Equal(CaptionLineKind.Words, CaptionLineKinds.Of(text));
}
