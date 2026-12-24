using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SeriesNamesTests
{
    private static readonly string New = char.ConvertFromUtf32(0x1F21F);

    private static readonly string Captioned = char.ConvertFromUtf32(0x1F211);

    private static readonly string Final = char.ConvertFromUtf32(0x1F221);

    [Theory(DisplayName = "an episode is read in each of the forms a programme name writes it")]
    [InlineData("架空の物語 #3", 3)]
    [InlineData("架空の物語 #03", 3)]
    [InlineData("架空の物語 ＃１２", 12)]
    [InlineData("架空の物語 第4話", 4)]
    [InlineData("架空の物語 第５回", 5)]
    [InlineData("架空の物語 6話", 6)]
    [InlineData("架空の物語 第一話", 1)]
    [InlineData("架空の物語 第十話", 10)]
    [InlineData("架空の物語 第十二話", 12)]
    [InlineData("架空の物語 第二十話", 20)]
    [InlineData("架空の物語 第九十九話", 99)]
    [InlineData("架空の物語(3)", 3)]
    [InlineData("架空の物語 （１２）", 12)]
    [InlineData("架空の物語(120)「架空の副題」", 120)]
    [InlineData("架空の物語 (4) 『架空の副題』", 4)]
    [InlineData("架空の物語(5)▽架空の話題", 5)]
    [InlineData("架空の物語(6)　架空の副題", 6)]
    [InlineData("架空の物語「架空の題(7)」", 7)]
    [InlineData("架空の物語『架空の題（８）』", 8)]
    public void AnEpisodeIsReadInEachForm(string name, int episode)
    {
        Assert.Equal(episode, SeriesNames.EpisodeOf(name));
        Assert.Equal("架空の物語", SeriesNames.Of(name));
    }

    [Theory(DisplayName = "a season, part or chapter number is not an episode, and stays in the series name")]
    [InlineData("架空の物語 第2期")]
    [InlineData("架空の物語 第3シーズン")]
    [InlineData("架空の物語 第2章")]
    [InlineData("架空の物語 第2部")]
    public void ASeasonNumberIsNotAnEpisode(string name)
    {
        Assert.Null(SeriesNames.EpisodeOf(name));
        Assert.Equal(name, SeriesNames.Of(name));
    }

    [Theory(DisplayName = "a number that is part of the name is not an episode")]
    [InlineData("架空の旅2001年")]
    [InlineData("架空の学園3年B組")]
    [InlineData("架空の旅(2001)")]
    [InlineData("架空の男(30)の旅")]
    [InlineData("架空の物語(HD版)")]
    public void ANumberInsideTheNameIsNotAnEpisode(string name)
    {
        Assert.Null(SeriesNames.EpisodeOf(name));
        Assert.Equal(name, SeriesNames.Of(name));
    }

    [Fact(DisplayName = "a season number stays while the episode after it is taken out")]
    public void ASeasonNumberStaysWhileTheEpisodeGoes()
    {
        Assert.Equal("架空の物語 第2期", SeriesNames.Of("架空の物語 第2期 #5"));
        Assert.Equal(5, SeriesNames.EpisodeOf("架空の物語 第2期 #5"));
    }

    [Fact(DisplayName = "the marks are taken out, whether written as symbols or in brackets, and leave one space where they stood between two")]
    public void TheMarksAreTakenOut()
    {
        Assert.Equal("架空の物語", SeriesNames.Of($"{New}架空の物語 #1{Captioned}"));
        Assert.Equal("架空の物語", SeriesNames.Of("[新]架空の物語[字] #1"));
        Assert.Equal("架空の物語", SeriesNames.Of("［終］架空の物語 #12"));
        Assert.Equal("架空の物語", SeriesNames.Of($"架空の物語 #12{Final}"));
        Assert.Equal("架空の物語 春の花", SeriesNames.Of("架空の物語 [再] 春の花"));
        Assert.Equal("架空の物語 春の花", SeriesNames.Of($"架空の物語 {New} 春の花 #1"));
    }

    [Theory(DisplayName = "BR-CD-011: the subtitle in 「」 or 『』 after an episode goes with it, however short the title before it, and whether or not a full-width space stands in it")]
    [InlineData("架空の物語 #3「架空の副題」", "架空の物語")]
    [InlineData("架空の物語 第3話 「架空の副題」", "架空の物語")]
    [InlineData("庭 #3「架空の副題」", "庭")]
    [InlineData("庭 #3 『架空の副題』", "庭")]
    [InlineData("庭 #3「架空の　長い　副題」", "庭")]
    [InlineData("庭 #3「架空の副題", "庭")]
    public void TheSubtitleAfterAnEpisodeGoes(string name, string series)
    {
        Assert.Equal(series, SeriesNames.Of(name));
        Assert.Equal(3, SeriesNames.EpisodeOf(name));
    }

    [Theory(DisplayName = "BR-CD-011: an episode goes before the name is cut at its first full-width space, so a name that begins with one keeps its title")]
    [InlineData("#5　架空の物語", "架空の物語")]
    [InlineData("第5話「架空の副題」　架空の物語　架空の添え書き", "架空の物語")]
    [InlineData("アニメ #5　架空の忍者", "アニメ 架空の忍者")]
    [InlineData("アニメ　#5　架空の忍者　架空の副題", "アニメ 架空の忍者")]
    [InlineData("☆アニメ #5　架空の忍者", "☆アニメ 架空の忍者")]
    [InlineData("【架空】アニメ #5　架空の副題", "【架空】アニメ")]
    public void ANameThatBeginsWithAnEpisodeKeepsItsTitle(string name, string series)
        => Assert.Equal(series, SeriesNames.Of(name));

    [Theory(DisplayName = "BR-CD-011: a number right behind a title that ends in アニメ ends the name, so what follows it is the subtitle and goes")]
    [InlineData("架空の庭アニメ #5　架空の副題", "架空の庭アニメ")]
    [InlineData("架空の庭アニメ　第5話　架空の副題", "架空の庭アニメ")]
    [InlineData("アニメ　架空の庭アニメ(5)　架空の副題", "アニメ 架空の庭アニメ")]
    [InlineData("架空の枠　架空の庭アニメ #5　架空の副題", "架空の枠")]
    public void ANumberEndsATitleThatEndsInAnime(string name, string series)
        => Assert.Equal(series, SeriesNames.Of(name));

    [Theory(DisplayName = "BR-CD-011: a subtitle that ends the name goes without an episode, in 「」 or 『』 or after ▽, half-width brackets folded")]
    [InlineData("アニメ 架空の忍者「架空の段」", "アニメ 架空の忍者")]
    [InlineData("アニメ 架空の忍者『架空の段』", "アニメ 架空の忍者")]
    [InlineData("アニメ 架空の忍者 ｢架空の段｣", "アニメ 架空の忍者")]
    [InlineData("アニメ 架空の忍者「架空の段」「後編」", "アニメ 架空の忍者")]
    [InlineData("アニメ 架空の忍者「架空の『巻』の段」", "アニメ 架空の忍者")]
    [InlineData("架空のニュース ▽架空の話題▽別の「架空の」話題", "架空のニュース")]
    [InlineData("架空の物語「架空の題」", "架空の物語")]
    [InlineData("架空の庭アニメ▽架空の話題", "架空の庭アニメ")]
    public void ASubtitleThatEndsTheNameGoes(string name, string series)
    {
        Assert.Equal(series, SeriesNames.Of(name));
        Assert.Null(SeriesNames.EpisodeOf(name));
    }

    [Theory(DisplayName = "BR-CD-011: what follows the number of an episode is that episode's own title and goes, in brackets or not, and what stands before the number is the series")]
    [InlineData("架空の物語 第12話 春の花か、夏の風か?", "架空の物語", 12)]
    [InlineData("架空の物語 第11話【春の花、咲く】", "架空の物語", 11)]
    [InlineData("架空の物語 #1 架空太郎 架空花子", "架空の物語", 1)]
    [InlineData("架空の物語#04架空の見どころ!", "架空の物語", 4)]
    [InlineData("架空の物語 １４０話 春の花（前編）", "架空の物語", 140)]
    [InlineData("架空の刑事(12)「架空の副題」（後編）", "架空の刑事", 12)]
    [InlineData("架空の物語 第１話〜第５話「架空の副題」他、架空の名作", "架空の物語", 1)]
    [InlineData("架空の物語 ★第3話/第4話", "架空の物語", 3)]
    [InlineData("架空の旅 第４回 春の花", "架空の旅", 4)]
    [InlineData("架空の歌 第2153回 【客】架空太郎", "架空の歌", 2153)]
    public void WhatFollowsTheNumberOfAnEpisodeGoes(string name, string series, int episode)
    {
        Assert.Equal(series, SeriesNames.Of(name));
        Assert.Equal(episode, SeriesNames.EpisodeOf(name));
    }

    [Theory(DisplayName = "BR-CD-011: a name in brackets right before the number is the title, not a subtitle, so two serials told apart only by it are two series")]
    [InlineData("海外ドラマ「架空の約束」 第123話", "海外ドラマ「架空の約束」")]
    [InlineData("海外ドラマ「架空の約束」 ★第５話「架空の副題」〔字幕〕", "海外ドラマ「架空の約束」")]
    [InlineData("海外ドラマ『架空の約束』　第５話", "海外ドラマ『架空の約束』")]
    [InlineData("大きなドラマ「架空の約束」(5)「架空の副題」", "大きなドラマ「架空の約束」")]
    public void ATitleInBracketsBeforeTheNumberStays(string name, string series)
    {
        Assert.Equal(series, SeriesNames.Of(name));
        Assert.False(SeriesNames.Link(SeriesNames.Of(name), SeriesNames.Of(name.Replace("架空の約束", "べつの旅", StringComparison.Ordinal))));
    }

    [Theory(DisplayName = "BR-CD-011: a topic after ▽ and the signs right before the number are no part of the series")]
    [InlineData("架空の捕物帳 ★第６話「架空の副題」", "架空の捕物帳")]
    [InlineData("架空の捕物帳▽第６話 架空の副題", "架空の捕物帳")]
    [InlineData("架空の捕物帳 ◆#6", "架空の捕物帳")]
    [InlineData("架空の旅日記▽架空の町(2)", "架空の旅日記")]
    [InlineData("庭▽第６話 架空の副題", "庭")]
    [InlineData("▽架空の特集 #6", "▽架空の特集")]
    public void ATopicAndSignsBeforeTheNumberGo(string name, string series) => Assert.Equal(series, SeriesNames.Of(name));

    [Theory(DisplayName = "BR-CD-011: a number in brackets before the number of the week is the episode")]
    [InlineData("【架空の朝】架空の花(64)第13週「架空の副題」", 64)]
    [InlineData("【架空の朝】架空の花（６５）第１３週「架空の副題」", 65)]
    [InlineData("【架空の朝】架空の花 (66) 第14週", 66)]
    public void ANumberBeforeTheWeekIsTheEpisode(string name, int episode)
    {
        Assert.Equal("【架空の朝】架空の花", SeriesNames.Of(name));
        Assert.Equal(episode, SeriesNames.EpisodeOf(name));
    }

    [Theory(DisplayName = "BR-CD-011: how many times an event was held, and how many episodes run in a row, are no number of an episode and stay in the name")]
    [InlineData("架空杯第106回架空の選手権 準決勝", "架空杯第106回架空の選手権 準決勝")]
    [InlineData("架空の杯 第71回架空記念", "架空の杯 第71回架空記念")]
    [InlineData("架空の夜 3話連続放送", "架空の夜 3話連続放送")]
    [InlineData("架空の夜 5話一挙放送", "架空の夜 5話一挙放送")]
    public void TheNumberOfAnEventOrOfEpisodesInARowStays(string name, string series)
    {
        Assert.Equal(series, SeriesNames.Of(name));
        Assert.Null(SeriesNames.EpisodeOf(name));
    }

    [Fact(DisplayName = "BR-CD-011: two days of a daily programme whose names differ only in the subtitle and the marks are one series")]
    public void TwoDaysDifferingOnlyInTheSubtitleAreOneSeries()
    {
        string? monday = SeriesNames.Of($"アニメ 架空の忍者「架空の巻物の段」{Captioned}");
        string? tuesday = SeriesNames.Of("[新]アニメ 架空の忍者「架空の手裏剣の段」[字]");

        Assert.Equal("アニメ 架空の忍者", monday);
        Assert.True(SeriesNames.Same(monday, tuesday));
        Assert.True(SeriesNames.Link(monday, tuesday));
    }

    [Theory(DisplayName = "BR-CD-011: a name in brackets is the programme's own, alone or after a word of fewer than four characters, and stays while a subtitle after it goes")]
    [InlineData("「架空の物語」", "「架空の物語」")]
    [InlineData("[新]「架空の物語」 #1", "「架空の物語」")]
    [InlineData("「架空の物語」「架空の副題」", "「架空の物語」")]
    [InlineData("アニメ「架空の物語」", "アニメ「架空の物語」")]
    [InlineData("▽架空の特集", "▽架空の特集")]
    public void ANameInBracketsStays(string name, string series)
    {
        Assert.Equal(series, SeriesNames.Of(name));
    }

    [Theory(DisplayName = "BR-CD-011: a numbered episode is told by its number and by all that the name says before it")]
    [InlineData("架空の物語 #5", "架空の物語", 5)]
    [InlineData("[再]架空の物語　第５話「架空の副題」", "架空の物語", 5)]
    [InlineData("架空の物語 第五話　架空の副題", "架空の物語", 5)]
    [InlineData("架空の物語(5)", "架空の物語", 5)]
    [InlineData("架空の物語 #5 #6", "架空の物語", 5)]
    [InlineData("架空の枠　架空の物語１１　#18", "架空の枠 架空の物語11", 18)]
    [InlineData("架空の枠 架空の物語3 #18", "架空の枠 架空の物語3", 18)]
    [InlineData("架空の物語▽架空の旅(2)", "架空の物語▽架空の旅", 2)]
    [InlineData("海外ドラマ「架空の約束」 第５５話", "海外ドラマ「架空の約束」", 55)]
    [InlineData("架空の物語　架空の予告!5話の見どころ", "架空の物語 架空の予告!", 5)]
    [InlineData("アニメ　架空の物語　第5話", "アニメ 架空の物語", 5)]
    [InlineData("アニメ庭　第5話", "アニメ庭", 5)]
    [InlineData("アニメ𠮷 #5", "アニメ𠮷", 5)]
    [InlineData("アニメ24 #5", "アニメ24", 5)]
    [InlineData("＜架空の枠＞アニメ #5", "<架空の枠>アニメ", 5)]
    [InlineData("架空の物語 [再] 春の花 #5", "架空の物語 春の花", 5)]
    [InlineData("架空の物語　🈞　春の花　#5", "架空の物語 春の花", 5)]
    [InlineData("架空の枠 　架空の物語 #5", "架空の枠 架空の物語", 5)]
    public void ANumberedEpisodeIsToldByWhatStandsBeforeItsNumber(string name, string title, int number)
        => Assert.Equal(new NumberedEpisode(title, number), SeriesNames.NumberedEpisodeOf(name));

    [Theory(DisplayName = "BR-CD-011: a name without a number, or with nothing before it but words that many programmes carry, in brackets or beside a sign too, tells no numbered episode")]
    [InlineData("架空の物語")]
    [InlineData("架空の物語 第2期")]
    [InlineData("第105回架空の大会")]
    [InlineData("[新]　#1 架空の物語")]
    [InlineData("アニメ　第5話　架空の物語")]
    [InlineData("TVアニメ「第5話」架空の物語")]
    [InlineData("新番組 スペシャル #5")]
    [InlineData("＜アニメ＞　#5　架空の物語")]
    [InlineData("【アニメ】#5「架空の副題」　架空の物語")]
    [InlineData("アニメ！ #5　架空の物語")]
    [InlineData("アニメ・第5話　架空の物語")]
    [InlineData("☆アニメ #5　架空の物語")]
    [InlineData("◇ #5　架空の物語")]
    public void ANameWithoutATitledNumberTellsNoEpisode(string name) => Assert.Null(SeriesNames.NumberedEpisodeOf(name));

    [Theory(DisplayName = "BR-CD-011: a programme's name is told without its marks, in letters of one width and with single spaces, and an empty one is none")]
    [InlineData("[新]架空の物語　＃１「架空の副題」🈑", "架空の物語 #1「架空の副題」")]
    [InlineData("架空の物語 #1「架空の副題」[字]", "架空の物語 #1「架空の副題」")]
    [InlineData("架空の物語", "架空の物語")]
    [InlineData("[新] 架空の物語 [字]", "架空の物語")]
    [InlineData("架空の物語 [字] 春の花", "架空の物語 春の花")]
    [InlineData("架空の物語　🈟　前編🈑", "架空の物語 前編")]
    [InlineData("架空の物語 　春の花", "架空の物語 春の花")]
    [InlineData("　[字]　", null)]
    [InlineData("[新]", null)]
    [InlineData("", null)]
    public void AProgrammesNameIsToldWithoutItsMarks(string name, string? told) => Assert.Equal(told, SeriesNames.ProgrammeNameOf(name));

    [Theory(DisplayName = "BR-CD-011: words that end in アニメ or アニメーション say what kind of programme it is, so the name in brackets or after a full-width space right behind them is the title, and stays")]
    [InlineData("TVアニメ「架空の物語」", "TVアニメ「架空の物語」")]
    [InlineData("ＴＶアニメ『架空の物語』 #3「架空の副題」", "TVアニメ『架空の物語』")]
    [InlineData("テレビアニメ「架空の物語」「架空の副題」", "テレビアニメ「架空の物語」")]
    [InlineData("架空のアニメーション「架空の物語」", "架空のアニメーション「架空の物語」")]
    [InlineData("＜架空の枠＞TVアニメ　架空の物語", "<架空の枠>TVアニメ 架空の物語")]
    [InlineData("アニメ　架空の忍者「架空の段」", "アニメ 架空の忍者")]
    [InlineData("アニメ　架空の忍者　第3話　架空の副題", "アニメ 架空の忍者")]
    [InlineData("[新]アニメーション　　架空の忍者　架空の副題", "アニメーション 架空の忍者")]
    [InlineData("アニメ　「架空の忍者」　第1話", "アニメ 「架空の忍者」")]
    [InlineData("TVアニメ 　 架空の忍者 　架空の副題", "TVアニメ 架空の忍者")]
    [InlineData("架空のアニメ", "架空のアニメ")]
    [InlineData("アニメ　第3話", "アニメ")]
    [InlineData("TVアニメ「架空の物語(3)」", "TVアニメ「架空の物語」")]
    [InlineData("アニメ▽架空の特集", "アニメ▽架空の特集")]
    [InlineData("アニメ館の夜「架空の副題」", "アニメ館の夜")]
    [InlineData("アニメ館の夜　架空の副題", "アニメ館の夜")]
    public void ATitleBehindWordsForAnAnimeStays(string name, string series)
    {
        Assert.Equal(series, SeriesNames.Of(name));
        Assert.Equal(series, SeriesNames.Of(series));
    }

    [Theory(DisplayName = "BR-CD-027: names that share five characters in a row, spaces aside, may be one work told apart by a season, a rerun or a word before it")]
    [InlineData("架空の物語", "架空の物語", true)]
    [InlineData("アニメ 架空の物語", "架空の物語", true)]
    [InlineData("二十周年企画 架空の物語傑作選", "架空の物語 PART2", true)]
    [InlineData("架空 の物語", "続・架空の 物語", true)]
    [InlineData("架空の物", "架空の物語", true)]
    [InlineData("続・架空の物", "架空の物語", false)]
    [InlineData("架空の庭", "架空の物語", false)]
    [InlineData("庭", "庭", true)]
    [InlineData("架空", "架空", true)]
    [InlineData("架空", "架空の町", false)]
    [InlineData("", "架空の物語", false)]
    [InlineData(null, "架空の物語", false)]
    [InlineData(null, null, false)]
    [InlineData("架空の物語 第2期", "アニメ 架空の物語 Season3", true)]
    [InlineData("アニメ 架空の庭", "架空の庭 第2期", true)]
    [InlineData("TVアニメ「架空の物語」", "テレビアニメ「架空の物語」", true)]
    [InlineData("アニメ「架空の庭」", "架空の庭 第2期", true)]
    [InlineData("アニメ『架空の庭』", "「架空の庭」", true)]
    [InlineData("アニメ「庭」", "アニメ「町」", false)]
    [InlineData("第2期 架空の庭", "架空の庭", true)]
    [InlineData("アニメ 庭", "庭", true)]
    [InlineData("アニメ 庭", "アニメ 庭 架空の副題", true)]
    [InlineData("アニメ 庭", "アニメ", false)]
    [InlineData("アニメ 庭", "アニメ 庭球の王子", false)]
    [InlineData("アニメ「庭」", "アニメ「庭」架空の副題", true)]
    [InlineData("新アニメ「架空の庭」", "新アニメ 架空の庭", true)]
    [InlineData("新アニメ「庭園の物」", "新アニメ 庭園の物語", true)]
    [InlineData("深夜アニメ『庭園』", "深夜アニメ 庭園 第2期", true)]
    [InlineData("新アニメ「庭園」", "新アニメ 庭球", false)]
    [InlineData("TVアニメ", "TVアニメ", true)]
    [InlineData("TVアニメ", "アニメ スペシャル", true)]
    [InlineData("TVアニメ", "TVアニメ「架空の物語」", false)]
    [InlineData("続・架空のスペシャル物語", "架空の物語", false)]
    public void NamesMayBeOneWork(string? one, string? other, bool may)
    {
        Assert.Equal(may, SeriesNames.MayBeOneWork(one, other));
        Assert.Equal(may, SeriesNames.MayBeOneWork(other, one));
    }

    [Theory(DisplayName = "BR-CD-027: words that many programmes carry, for an anime, a season or the way it is broadcast, make no two works one")]
    [InlineData("TVアニメ")]
    [InlineData("テレビアニメ")]
    [InlineData("ミニアニメ")]
    [InlineData("ショートアニメ")]
    [InlineData("アニメーション")]
    [InlineData("アニメ化記念")]
    [InlineData("Season2")]
    [InlineData("SEASON 2")]
    [InlineData("2nd Season")]
    [InlineData("Second Season")]
    [InlineData("First Season")]
    [InlineData("Third Season")]
    [InlineData("Fourth Season")]
    [InlineData("Final Season")]
    [InlineData("TVシリーズ")]
    [InlineData("シーズン 10")]
    [InlineData("第2シーズン")]
    [InlineData("第十二クール")]
    [InlineData("第 2 シリーズ")]
    [InlineData("放送開始25周年記念")]
    [InlineData("劇場版公開記念")]
    [InlineData("映画公開記念特番")]
    [InlineData("放送直前特別番組")]
    [InlineData("新番組スペシャル")]
    [InlineData("最終回一挙放送")]
    [InlineData("再放送特別編")]
    [InlineData("総集編傑作選")]
    [InlineData("セレクション放送")]
    [InlineData("HDリマスター版")]
    [InlineData("デジタルリマスター")]
    [InlineData("10月スタート")]
    [InlineData("ロードショー")]
    [InlineData("クリスマス特番")]
    public void CommonWordsMakeNoTwoWorksOne(string words)
    {
        Assert.False(SeriesNames.MayBeOneWork($"架空の庭 {words}", $"べつの町 {words}"));
        Assert.False(SeriesNames.MayBeOneWork($"{words} 架空の庭", $"{words} べつの町"));
        Assert.True(SeriesNames.MayBeOneWork($"{words} 架空の庭", $"架空の庭 {words}"));
    }

    [Theory(DisplayName = "a series name read again is the same, and one kept by the rule before subtitles went is made as it is now")]
    [InlineData("アニメ 架空の忍者「架空の段」", "アニメ 架空の忍者")]
    [InlineData("架空の物語 第2期", "架空の物語 第2期")]
    [InlineData("架空の物語", "架空の物語")]
    [InlineData("「架空の物語」", "「架空の物語」")]
    [InlineData("アニメ「架空の物語」", "アニメ「架空の物語」")]
    public void ASeriesNameReadAgainIsTheSame(string kept, string series)
    {
        Assert.Equal(series, SeriesNames.Of(kept));
        Assert.Equal(series, SeriesNames.Of(SeriesNames.Of(kept)!));
    }

    [Fact(DisplayName = "every episode in the name is taken out, and the first one is the episode")]
    public void EveryEpisodeIsTakenOut()
    {
        Assert.Equal("架空の物語", SeriesNames.Of("架空の物語 #7 #8"));
        Assert.Equal(7, SeriesNames.EpisodeOf("架空の物語 #7 #8"));
    }

    [Fact(DisplayName = "the name is cut at its first full-width space, after the marks and spaces at its ends")]
    public void TheNameIsCutAtTheFirstFullWidthSpace()
    {
        Assert.Equal("架空の物語", SeriesNames.Of("架空の物語　第3話「架空の副題」"));
        Assert.Equal("架空の物語", SeriesNames.Of($"{New}　架空の物語　架空の添え書き"));
        Assert.Equal("架空の物語", SeriesNames.Of("　架空の物語　"));
        Assert.Equal(3, SeriesNames.EpisodeOf("架空の物語　第3話「架空の副題」"));
    }

    [Fact(DisplayName = "the name is folded with NFKC")]
    public void TheNameIsFolded()
    {
        Assert.Equal("ABC物語", SeriesNames.Of("ＡＢＣ物語 #2"));
    }

    [Fact(DisplayName = "a name that is nothing but marks and an episode has no series name")]
    public void ANameOfNothingButMarksHasNoSeriesName()
    {
        Assert.Null(SeriesNames.Of($"{New} #1"));
        Assert.Null(SeriesNames.Of(string.Empty));
        Assert.Null(SeriesNames.EpisodeOf("架空の物語"));
    }

    [Fact(DisplayName = "an episode too large to count is not read")]
    public void AnEpisodeTooLargeIsNotRead()
    {
        Assert.Null(SeriesNames.EpisodeOf("架空の物語 #99999999999"));
    }
}
