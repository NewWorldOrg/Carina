using System.Text;

using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class CommonLetterPairsTests
{
    [Theory(DisplayName = "BR-CD-034: two letters are common when more than one name in two hundred holds them, and of a few names when more than two do")]
    [InlineData(1, 1, false)]
    [InlineData(2, 2, false)]
    [InlineData(3, 3, true)]
    [InlineData(199, 2, false)]
    [InlineData(199, 3, true)]
    [InlineData(599, 2, false)]
    [InlineData(599, 3, true)]
    [InlineData(600, 3, false)]
    [InlineData(600, 4, true)]
    [InlineData(1199, 5, false)]
    [InlineData(1199, 6, true)]
    [InlineData(1200, 6, false)]
    [InlineData(1200, 7, true)]
    public void MoreThanOneInTwoHundredIsCommon(int names, int holding, bool common)
        => Assert.Equal(common, IsCommon("食堂", [.. Enumerable.Range(0, names).Select(at => at < holding ? $"食堂{at}" : $"no {at}")]));

    [Fact(DisplayName = "BR-CD-034: a name counts once however often it is broadcast, two letters once however often a name holds them, and a name left blank not at all")]
    public void ANameCountsOnce()
    {
        string[] guide = ["食堂めぐり食堂だより食堂", .. Enumerable.Repeat("山の食堂", 9)];

        Assert.False(IsCommon("食堂", guide));
        Assert.True(IsCommon("食堂", [.. guide, "川の食堂"]));
        Assert.True(IsCommon("食堂", [.. Enumerable.Range(0, 599).Select(at => at < 3 ? $"食堂{at}" : $"no {at}"), " ", string.Empty]));
    }

    [Fact(DisplayName = "BR-CD-034: names are counted as they are matched, without their marks and in one spelling")]
    public void NamesAreCountedAsTheyAreMatched()
        => Assert.True(IsCommon("ツア", ["春のツアー", "ﾂｱｰの記録[字]", "山のツ・アー🈑"]));

    [Fact(DisplayName = "BR-CD-034: without names no two letters are common")]
    public void WithoutNamesNothingIsCommon() => Assert.False(CommonLetterPairs.None.Has((new Rune('食'), new Rune('堂'))));

    [Fact(DisplayName = "BR-CD-034: common letters of the next programme's name tell nothing, and the rest of the name still does")]
    public void CommonLettersTellNothing()
    {
        CommonLetterPairs common = CommonLetterPairs.Of(["本日の食堂", "本日の歌", "本日の旅", "春の食堂", "夏の食堂"]);
        ProgrammeNames names = ProgrammeNames.Of("星空探偵団", "本日の海辺食堂", common);

        Assert.True(ProgrammeNames.Of("星空探偵団", "本日の海辺食堂").NameTheNextProgramme("本日の食堂"));
        Assert.False(names.NameTheNextProgramme("本日の食堂"));
        Assert.False(names.NameTheNextProgramme("本日も海辺で"));
        Assert.True(names.NameTheNextProgramme("海辺食"));
    }

    [Fact(DisplayName = "BR-CD-033, BR-CD-034: the programme's own name is asked for whole, however common its letters are")]
    public void ItsOwnNameIsAskedForWhole()
    {
        ProgrammeNames names = ProgrammeNames.Of("星空探偵団", "海辺食堂", CommonLetterPairs.Of(["星空探偵団", "星空探偵団の夏", "星空探偵団の冬"]));

        Assert.True(names.AnnounceTheNextEpisode("次回の星空探偵団"));
        Assert.True(names.NameTheNextProgramme("海辺食堂"));
        Assert.False(names.NameTheNextProgramme("星空探偵団のあとは海辺食堂"));
    }

    private static bool IsCommon(string pair, string[] names) => CommonLetterPairs.Of(names).Has((new Rune(pair[0]), new Rune(pair[1])));
}
