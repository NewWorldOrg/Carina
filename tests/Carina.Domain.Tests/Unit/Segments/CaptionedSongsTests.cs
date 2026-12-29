using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.CaptionScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class CaptionedSongsTests
{
    [Theory(DisplayName = "BR-CD-038: a line of song marks, with lyrics or without, is a song; words, words with a song mark and nothing are not")]
    [InlineData(CaptionLineKind.SongMark, true)]
    [InlineData(CaptionLineKind.Lyrics, true)]
    [InlineData(CaptionLineKind.Words, false)]
    [InlineData(CaptionLineKind.SongMarkAndWords, false)]
    [InlineData(CaptionLineKind.Nothing, false)]
    public void ALineOfSongMarksIsASong(CaptionLineKind kind, bool song)
        => Assert.Equal(song ? [(60d, 100d)] : [], Edges(ThemeScenes.Readings.Filmed((60, 100)).Saying((0, Nothing), (60, kind), (100, Nothing))));

    [Fact(DisplayName = "BR-CD-038: a line lasts until the next one, and the last one until the recording ends")]
    public void ALineLastsUntilTheNext()
    {
        CaptionedSong last = Assert.Single(Of(ThemeScenes.Readings.WithoutTheLogo(second => second >= 1700).Changing(1700, 90).Saying((0, Words), (1650, Nothing), (1700, Marks))));

        Assert.Equal((1700, 1800), (last.Starts.TotalSeconds, last.Ends.TotalSeconds));
    }

    [Theory(DisplayName = "BR-CD-038: a line starting less than 0.3 of a second before adverts is in them, and one before that goes on with the song")]
    [InlineData(129.69, 130)]
    [InlineData(129.71, 125.72)]
    public void ALineStartingJustBeforeAdvertsIsInThem(double starts, double ends)
        => Assert.Equal([(110.5, ends)], Edges(ThemeScenes.Readings.Silent(130, 145, 160).WithoutTheLogo(second => second is >= 100 and < 170).Singing((110, 125.72), (starts, 160))));

    [Theory(DisplayName = "BR-CD-038: a line starting in adverts is no song, and one starting no more than 0.3 of a second before they end is")]
    [InlineData(29.8, false)]
    [InlineData(50, false)]
    [InlineData(59.6, false)]
    [InlineData(59.8, true)]
    public void ALineStartingInAdvertsIsNoSong(double starts, bool song)
        => Assert.Equal(song, Edges(ThemeScenes.Readings.Silent(30, 45, 60).WithoutTheLogo(second => second is >= 30 and < 100).Singing((starts, 100))).Length is 1);

    [Fact(DisplayName = "BR-CD-038: what lies before the programme starts counts as adverts")]
    public void WhatLiesBeforeTheProgrammeIsNoSong()
    {
        SyntheticReadings readings = ThemeScenes.Readings.Silent(41.7).WithoutTheLogo(second => second < 110).Singing((20, 40), (41.7, 100));

        Assert.Equal([(41.7, 100)], Edges(readings, Documentary(starts: 40)));
        Assert.Equal(2, Edges(readings, Documentary(starts: 0)).Length);
    }

    [Fact(DisplayName = "BR-CD-038: a line adverts start in ends where they do")]
    public void ALineEndsWhereAdvertsStart()
        => Assert.Equal([(60, 100)], Edges(ThemeScenes.Readings.Changing(60, 90).Silent(100, 115, 130, 145).WithoutTheLogo(second => second is >= 60 and < 145).Singing((60, 120))));

    [Fact(DisplayName = "BR-CD-038: a film goes on from one line of a song to the next, over nothing shown for up to four seconds, as often as they follow one another")]
    public void AFilmGoesOnToTheNextLine()
    {
        SyntheticReadings readings = ThemeScenes.Readings.Filmed((60, 140));

        Assert.Equal([(60, 140)], Edges(readings.Saying((0, Nothing), (60, Marks), (80, CaptionLineKind.Lyrics), (100, Nothing), (104, Marks), (140, Nothing))));
        Assert.Equal([(60, 100), (104.6, 140)], Edges(readings.Saying((0, Nothing), (60, Marks), (100, Nothing), (104.1, Marks), (140, Nothing))));
    }

    [Fact(DisplayName = "BR-CD-038: a silence as one line of a song follows another at once is the song's own")]
    public void ASilenceInsideASongEndsNothing()
        => Assert.Equal([(60, 100)], Edges(ThemeScenes.Readings.Filmed((60, 100)).QuietAround(80.2, 0.6).Saying((0, Nothing), (60, Marks), (80, CaptionLineKind.Lyrics), (100, Nothing))));

    [Theory(DisplayName = "BR-CD-038: a line of words between two lines of a song parts them")]
    [InlineData(CaptionLineKind.Words)]
    [InlineData(CaptionLineKind.SongMarkAndWords)]
    public void WordsPartTwoSongs(CaptionLineKind words)
    {
        CaptionedSong[] songs = Of(ThemeScenes.Readings.Filmed((60, 140)).Saying((0, Nothing), (60, Marks), (100, words), (102, Marks), (140, Nothing)));

        Assert.Equal([(60d, 98.5), (102.5, 140d)], songs.Select(song => (song.Starts.TotalSeconds, song.Ends.TotalSeconds)));
    }

    [Theory(DisplayName = "BR-CD-038: nobody speaks from 0.3 of a second before a song's line, or from the end of the words before it, until another sound comes after the line or words do")]
    [InlineData(20, 130, 59.7, 110)]
    [InlineData(59.7, 130, 59.7, 110)]
    [InlineData(59.8, 105, 59.8, 105)]
    [InlineData(60, 100, 60, 100)]
    public void NobodySpeaksAroundASong(double before, double after, double from, double until)
    {
        SyntheticReadings readings = ThemeScenes.Readings.Quiet(100, 110, SyntheticReadings.DiedAway).Filmed((60, 100));
        (double, CaptionLineKind)[] gap = after > 100 ? [(100, Nothing), (after, Words)] : [(100, Words)];

        Assert.Equal(Span(from, until), Assert.Single(Of(readings.Saying([(0, Words), .. before < 60 ? new[] { (before, Nothing) } : [], (60, Marks), .. gap]))).Unspoken);
    }

    [Fact(DisplayName = "BR-CD-038: what lies between two lines of one film is told, as nothing says that nobody speaks there, and what lies there for 0.3 of a second or less is not")]
    public void WhatLiesBetweenTwoLinesIsTold()
    {
        SyntheticReadings readings = ThemeScenes.Readings.Filmed((60, 140));

        Assert.Equal(
            [Span(80, 83), Span(100, 100.4)],
            Assert.Single(Of(readings.Saying((0, Nothing), (60, Marks), (80, Nothing), (83, Marks), (100, Nothing), (100.4, Marks), (120, Nothing), (120.3, Marks), (140, Nothing)))).Unsung);
        Assert.Empty(Assert.Single(Of(readings.Saying((0, Nothing), (60, Marks), (80, CaptionLineKind.Lyrics), (140, Nothing)))).Unsung);
        Assert.All(Of(readings.Saying((0, Nothing), (60, Marks), (100, Nothing), (104.1, Marks), (140, Nothing))), song => Assert.Empty(song.Unsung));
    }

    [Fact(DisplayName = "BR-CD-038: a film whose song plays on over the next scene ends as the logo returns, and a line after it is a song of its own")]
    public void ASongPlayingOnLeavesTheNextLineItsOwn()
        => Assert.Equal([(60, 110), (150, 190)], Edges(ThemeScenes.Readings.Filmed((60, 110), (150, 190)).Singing((60, 140), (150, 190))));

    [Theory(DisplayName = "BR-CD-038: a song whose line plays on over a scene with the logo back ends before the scene, whether or not the picture changed as the logo returned")]
    [InlineData(90, 110)]
    [InlineData(49, 108.4)]
    public void ASongPlayingOnOverTheNextSceneEndsBeforeIt(byte change, double ends)
        => Assert.Equal([(60, ends)], Edges(ThemeScenes.Readings.Changing(60, 90).Changing(110, change).WithoutTheLogo(second => second is >= 60 and < 110).Singing((60, 130))));

    [Fact(DisplayName = "BR-CD-038: a line of a song the logo is back in before its film could start has no film")]
    public void ALineTheLogoIsBackInAtOnceHasNoFilm()
        => Assert.Empty(Edges(ThemeScenes.Readings.WithoutTheLogo(second => second is 59 or 60 or 61 or >= 73 and < 110).Singing((60, 110))));

    [Fact(DisplayName = "BR-CD-038: a line of a song under the logo has no film, and the one after it is still read")]
    public void ALineUnderTheLogoHasNoFilm()
        => Assert.Equal([(150, 190)], Edges(ThemeScenes.Readings.Filmed((150, 190)).Singing((60, 100), (150, 190))));

    [Fact(DisplayName = "BR-CD-038: a line of a song that followed at once is read again on its own when the logo returned before it")]
    public void ALineAfterTheLogosReturnIsReadAgain()
        => Assert.Equal([(60, 75), (85, 120)], Edges(ThemeScenes.Readings.Filmed((60, 75), (85, 120)).Saying((0, Nothing), (60, Marks), (80, CaptionLineKind.Lyrics), (120, Nothing))));

    [Fact(DisplayName = "nothing is read without readings, the logo and what lies around")]
    public void NothingIsReadWithoutWhatItReads()
    {
        SegmentEvidence evidence = Sung((60, 100)).Evidence();
        ThemeSurroundings around = ThemeScenes.Surroundings(evidence, Documentary());

        Assert.Throws<ArgumentNullException>(() => CaptionedSongs.Of(null!, around.Logo!, around));
        Assert.Throws<ArgumentNullException>(() => CaptionedSongs.Of(evidence, null!, around));
        Assert.Throws<ArgumentNullException>(() => CaptionedSongs.Of(evidence, around.Logo!, null!));
    }

    private static CaptionedSong[] Of(SyntheticReadings readings, SegmentContext? context = null)
    {
        SegmentEvidence evidence = readings.Evidence();
        ThemeSurroundings around = ThemeScenes.Surroundings(evidence, context ?? Documentary());

        return [.. CaptionedSongs.Of(evidence, around.Logo!, around)];
    }

    private static (double From, double To)[] Edges(SyntheticReadings readings, SegmentContext? context = null)
        => [.. Of(readings, context).Select(song => (Math.Round(song.Starts.TotalSeconds, 3), Math.Round(song.Ends.TotalSeconds, 3)))];

    private static SoundSpan Span(double from, double to) => new(TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to));
}
