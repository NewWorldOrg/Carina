using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ProgrammeNamesTests
{
    [Theory(DisplayName = "BR-CD-034: a name and what was heard are folded alike, and lose the marks of the broadcast and all that is neither a letter nor a number")]
    [InlineData("架空の物語　第3話「はじまり」[字][デ]", "架空の物語第3話はじまり")]
    [InlineData("架空の物語🈑🈓🈟", "架空の物語")]
    [InlineData("ＡＢＣ　ｱﾆﾒ!! Ｎｉｇｈｔ_2", "abcアニメnight2")]
    [InlineData("時々、ラーメン・ツアー〜", "時々ラーメンツアー")]
    [InlineData("[新番組] 物語", "新番組物語")]
    [InlineData("", "")]
    public void NamesAndWordsAreFoldedAlike(string text, string told) => Assert.Equal(told, ProgrammeNames.Told(text));

    [Theory(DisplayName = "BR-CD-033: the programme announces its own next episode when three letters of its name in a row and a saying for the next episode are heard")]
    [InlineData("次回の星空探偵団は", true)]
    [InlineData("次回は星空探偵団", true)]
    [InlineData("次回も星空探偵団", true)]
    [InlineData("星空探偵団、また次回", true)]
    [InlineData("星空探偵団、また来週", true)]
    [InlineData("星空探偵団、お楽しみに", true)]
    [InlineData("星空探偵団の、お話をお送りしました", true)]
    [InlineData("次回の星空探", true)]
    [InlineData("次回の星空と探偵", false)]
    [InlineData("次回の冒険", false)]
    [InlineData("次回、星空探偵団", false)]
    [InlineData("星空探偵団を見よう", false)]
    [InlineData("", false)]
    public void TheNextEpisodeIsAnnounced(string heard, bool announced)
        => Assert.Equal(announced, ProgrammeNames.Of("星空探偵団", null).AnnounceTheNextEpisode(heard));

    [Theory(DisplayName = "BR-CD-033: what sells something announces no next episode, though it names the programme and the next time")]
    [InlineData("発売")]
    [InlineData("1000円")]
    [InlineData("ブルーレイ")]
    [InlineData("ＤＶＤ")]
    [InlineData("公開")]
    [InlineData("劇場")]
    [InlineData("検索")]
    [InlineData("CM")]
    [InlineData("配信中")]
    public void WhatSellsAnnouncesNothing(string selling)
        => Assert.False(ProgrammeNames.Of("星空探偵団", null).AnnounceTheNextEpisode($"次回の星空探偵団もお楽しみに。{selling}"));

    [Fact(DisplayName = "BR-CD-033: the next programme's name takes nothing away from the programme's own")]
    public void TheNextNameTakesNothingFromItsOwn()
        => Assert.True(ProgrammeNames.Of("星空探偵団", "星空探偵団スペシャル").AnnounceTheNextEpisode("次回の星空探偵団"));

    [Theory(DisplayName = "BR-CD-034: the next programme is named by three letters of its name in a row or by two different words of it")]
    [InlineData("このあとは海辺食堂", true)]
    [InlineData("海辺食", true)]
    [InlineData("海辺の食堂", true)]
    [InlineData("海辺で海辺を", false)]
    [InlineData("海辺", false)]
    [InlineData("このあとすぐ", false)]
    [InlineData("", false)]
    public void TheNextProgrammeIsNamed(string heard, bool named)
        => Assert.Equal(named, ProgrammeNames.Of("星空探偵団", "海辺食堂").NameTheNextProgramme(heard));

    [Theory(DisplayName = "BR-CD-034: the next programme is not named where three letters of the programme's own name are heard in a row or its next episode is announced")]
    [InlineData("星空のあとは海辺食堂", true)]
    [InlineData("星空探のあとは海辺食堂", false)]
    [InlineData("次回は海辺食堂", false)]
    [InlineData("海辺食堂お楽しみに", false)]
    public void ItsOwnNameKeepsTheNextFromBeingNamed(string heard, bool named)
        => Assert.Equal(named, ProgrammeNames.Of("星空探偵団", "海辺食堂").NameTheNextProgramme(heard));

    [Theory(DisplayName = "BR-CD-034: two letters both names hold tell neither from the other")]
    [InlineData("木曜劇場", false)]
    [InlineData("木曜劇場海辺食堂", true)]
    public void WhatBothNamesHoldTellsNeither(string heard, bool named)
        => Assert.Equal(named, ProgrammeNames.Of("木曜劇場 星空探偵団", "木曜劇場 海辺食堂").NameTheNextProgramme(heard));

    [Theory(DisplayName = "BR-CD-034: two letters of hiragana, Latin letters and numbers alone are no word of a name")]
    [InlineData("きのうのおはなし", "きのうのおはなし")]
    [InlineData("night 2000", "NIGHT2000")]
    [InlineData("ゝゟ", "ゝゟ")]
    public void PlainLettersAreNoWord(string heard, string next)
        => Assert.False(ProgrammeNames.Of("星空探偵団", next).NameTheNextProgramme(heard));

    [Theory(DisplayName = "BR-CD-034: two letters of which only one is plain are a word of a name")]
    [InlineData("春の海", true)]
    [InlineData("春のうた", false)]
    [InlineData("Ｘデー", true)]
    public void OneLetterThatIsNotPlainMakesAWord(string next, bool named)
        => Assert.Equal(named, ProgrammeNames.Of("星空探偵団", next).NameTheNextProgramme(next));

    [Fact(DisplayName = "BR-CD-034: with no next programme known none is named")]
    public void NoNextProgrammeIsNamed() => Assert.False(ProgrammeNames.Of("星空探偵団", null).NameTheNextProgramme("海辺食堂"));

    [Fact(DisplayName = "BR-CD-034: a letter written in two halves is one letter")]
    public void ALetterInTwoHalvesIsOneLetter()
    {
        ProgrammeNames names = ProgrammeNames.Of("星空探偵団", "𠮷野食堂");

        Assert.False(names.NameTheNextProgramme("𠮷野"));
        Assert.True(names.NameTheNextProgramme("𠮷野食"));
    }
}
