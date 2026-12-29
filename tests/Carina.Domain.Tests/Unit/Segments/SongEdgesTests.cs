using Carina.Domain.Programmes;
using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SongEdgesTests
{
    private const SongEdgeCue Logo = SongEdgeCue.Logo;

    private const SongEdgeCue Silence = SongEdgeCue.Silence;

    private const SongEdgeCue Adverts = SongEdgeCue.Adverts;

    private const SongEdgeCue Caption = SongEdgeCue.Caption;

    [Fact(DisplayName = "BR-CD-038: with nothing around it a film starts half a second after its line of a song, as somebody may still be speaking when the line appears, and ends where the line does")]
    public void AFilmIsAsLongAsItsLine()
    {
        SyntheticReadings readings = Gone(60, 110);

        Assert.Equal((100, Caption), End(readings));
        Assert.Equal((60.5, Caption), Start(readings));
    }

    [Theory(DisplayName = "BR-CD-038: a film ends at the strongest change of at least 50 from 1.6 seconds before the second the logo returns in, no more than three seconds after its line, and without one where its line does, but no later than 1.6 seconds before that second")]
    [InlineData(101, 101, 50, 101, Logo)]
    [InlineData(101, 101, 49, 99.4, Caption)]
    [InlineData(102, 102, 49, 100, Caption)]
    [InlineData(102, 100.4, 50, 100.4, Logo)]
    [InlineData(102, 100.35, 50, 100, Caption)]
    [InlineData(102, 102.1, 50, 102.1, Logo)]
    [InlineData(102, 102.15, 50, 100, Caption)]
    [InlineData(103, 103, 50, 103, Logo)]
    [InlineData(103, 103.05, 50, 100, Caption)]
    public void AFilmEndsAsTheLogoReturns(int returns, double changes, byte change, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(Gone(60, returns).Changing(changes, change)));

    [Theory(DisplayName = "BR-CD-038: of two changes before the logo returns the stronger is the end")]
    [InlineData(90, 80, 100.8)]
    [InlineData(80, 90, 101.5)]
    public void TheStrongerChangeIsTheEnd(byte first, byte second, double ends)
        => Assert.Equal((ends, Logo), End(Gone(60, 102).Changing(100.8, first).Changing(101.5, second)));

    [Fact(DisplayName = "BR-CD-038: a logo still on as the line starts has not returned")]
    public void ALogoStillOnHasNotReturned()
        => Assert.Equal((102, Logo), End(Gone(67, 102).Changing(64, 90).Changing(102, 90)));

    [Theory(DisplayName = "BR-CD-038: a film ends in no silence and at no adverts later than 0.3 of a second after the logo returned without a change of the picture")]
    [InlineData(true, 102.3, 102.3, Silence)]
    [InlineData(true, 102.34, 100, Caption)]
    [InlineData(false, 101.3, 101.3, Adverts)]
    [InlineData(false, 101.34, 99.4, Caption)]
    public void AFilmEndsBeforeTheLogoIsBack(bool silent, double at, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(silent ? Gone(60, 102).QuietAround(at, 0.6) : WithAdverts(Logoed(second => second is >= 60 and < 101 or >= 104 and < 200), at)));

    [Theory(DisplayName = "BR-CD-038: the logo returns when it is shown after it was gone, and in three of the four seconds from then on")]
    [InlineData(new[] { 102 }, 101)]
    [InlineData(new[] { 102, 103 }, 100)]
    public void TheLogoReturnsForThreeOfFourSeconds(int[] goneAgain, double ends)
        => Assert.Equal(ends, End(Logoed(second => second is >= 60 and < 101 || goneAgain.Contains(second)).Changing(101, 90)).At);

    [Theory(DisplayName = "BR-CD-038: a film ends inside its line when the logo returns there, as a song may play on over the next scene: with a change of at least 50 three of four seconds that show it are enough, and without one it has to stay for six of seven")]
    [InlineData(new[] { 80, 81, 82, 83, 84, 85 }, 50, 80, Logo)]
    [InlineData(new[] { 80, 81, 82, 84, 85, 86 }, 50, 80, Logo)]
    [InlineData(new[] { 80, 81, 82 }, 50, 80, Logo)]
    [InlineData(new[] { 80, 81, 83 }, 50, 80, Logo)]
    [InlineData(new[] { 80, 81 }, 50, 100, Caption)]
    [InlineData(new[] { 80, 81, 82, 83, 84, 85 }, 49, 78.4, Logo)]
    [InlineData(new[] { 80, 81, 82, 84, 85, 86 }, 49, 78.4, Logo)]
    [InlineData(new[] { 80, 81, 82, 83, 84 }, 49, 100, Caption)]
    [InlineData(new[] { 80, 81, 83, 85, 86, 88 }, 49, 100, Caption)]
    public void AFilmEndsInsideItsLine(int[] shown, byte change, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(Logoed(second => second is >= 60 and < 130 && !shown.Contains(second)).Changing(80, change)));

    [Theory(DisplayName = "BR-CD-038: a logo shown for a moment in the first three seconds after it left has not returned, however hard the picture changed")]
    [InlineData(62, false)]
    [InlineData(63, true)]
    public void ALogoSeenAgainAtOnceHasNotReturned(int again, bool returned)
        => Assert.Equal(returned, End(Logoed(second => second is >= 60 and < 130 && (second < again || second >= again + 3)).Changing(again, 90)).At <= again);

    [Theory(DisplayName = "BR-CD-038: before adverts that leave no seven seconds, the logo has returned when it is shown until they start, for at least three seconds and with no more than one missing")]
    [InlineData(new[] { 96, 97, 98, 99 }, 94.4, Logo)]
    [InlineData(new[] { 96, 97, 99 }, 94.4, Logo)]
    [InlineData(new[] { 97, 98, 99 }, 95.4, Logo)]
    [InlineData(new[] { 97, 99 }, 100, Adverts)]
    [InlineData(new[] { 98, 99 }, 100, Adverts)]
    public void ALogoShownUntilTheAdvertsHasReturned(int[] shown, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(WithAdverts(Logoed(second => second is >= 60 and < 200 && !shown.Contains(second)), 100)));

    [Fact(DisplayName = "BR-CD-038: where the picture broke off before the sound the logo is not known to have returned, and the film ends where the adverts start")]
    public void ALogoNoLongerReadHasNotReturned()
    {
        SyntheticReadings readings = WithAdverts(Readings.Corners(SyntheticCorners.Drawn(1701, SyntheticCorners.TopRight, second => second < 1680, 1)).Quiet(1705, 1710, SyntheticReadings.DiedAway), 1706);

        Assert.Equal((1706, Adverts), Told(Edges(readings).EndOf(Seconds(1680), Seconds(1705), null, null)!));
    }

    [Theory(DisplayName = "BR-CD-038: the logo's return is looked for until six seconds after the line, and no silence after it ends the film")]
    [InlineData(105, 100, Caption)]
    [InlineData(106, 105.8, Silence)]
    public void TheLogoReturnsWithinSixSeconds(int returns, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(Gone(60, returns).QuietAround(105.8, 4)));

    [Fact(DisplayName = "BR-CD-038: a film ends where adverts start however soon after that words are shown")]
    public void TheWordsAfterAdvertsStartAreTheirs()
        => Assert.Equal((101, Adverts), End(WithAdverts(Gone(60, 200), 101), 101.5));

    [Theory(DisplayName = "BR-CD-038: a logo that returns in the last second of the line has returned, with a change of the picture and without one")]
    [InlineData(new[] { 100, 101, 102, 103 }, 50, 99.6)]
    [InlineData(new[] { 100, 101, 103 }, 50, 99.6)]
    [InlineData(new[] { 100, 101, 102, 103 }, 49, 98.4)]
    [InlineData(new[] { 100, 101, 103 }, 49, 98.4)]
    public void ALogoBackInTheLastSecondHasReturned(int[] shown, byte change, double ends)
        => Assert.Equal(ends, Told(Edges(Logoed(second => second is >= 60 and < 130 && !shown.Contains(second)).Changing(99.6, change)).EndOf(Seconds(60), Seconds(100.9), null, null)!).At);

    [Theory(DisplayName = "BR-CD-038: a logo that returns inside the line without a change of at least 50 ends the film at the last such change of the ten seconds before it, and without one 1.6 seconds before it")]
    [InlineData(90, 50, 90)]
    [InlineData(90, 49, 88.4)]
    [InlineData(88.4, 50, 88.4)]
    [InlineData(85, 50, 85)]
    [InlineData(80, 50, 80)]
    [InlineData(79.9, 90, 88.4)]
    public void AFilmEndsBeforeTheLogoThatStays(double changes, byte change, double ends)
        => Assert.Equal((ends, Logo), End(Gone(60, 90).Changing(changes, change)));

    [Fact(DisplayName = "BR-CD-038: of the changes long before the logo returned the last is the end, however hard the ones before it")]
    public void TheLastChangeBeforeTheReturnIsTheEnd()
        => Assert.Equal((85, Logo), End(Gone(60, 90).Changing(82, 200).Changing(85, 50)));

    [Fact(DisplayName = "BR-CD-038: of the changes just before the logo returned the strongest is the end, and one after it is none")]
    public void NoChangeAfterTheReturnIsTheEnd()
    {
        Assert.Equal((88.6, Logo), End(Gone(60, 90).Changing(88.6, 200).Changing(89.9, 50)));
        Assert.Equal((88.4, Logo), End(Gone(60, 90).Changing(93, 90)));
    }

    [Theory(DisplayName = "BR-CD-038: a logo that is lost again for up to three seconds before it stays had returned when it was first shown")]
    [InlineData(new[] { 92, 93, 94 }, 88.4)]
    [InlineData(new[] { 91, 93, 94, 96 }, 88.4)]
    [InlineData(new[] { 92, 93, 94, 95 }, 94.4)]
    public void ALogoLostAgainHadReturned(int[] lost, double ends)
        => Assert.Equal((ends, Logo), End(Logoed(second => second is >= 60 and < 90 || lost.Contains(second))));

    [Theory(DisplayName = "BR-CD-038: a logo that stays from soon after the line starts ends the film there")]
    [InlineData(61, 59.4)]
    [InlineData(63, 61.4)]
    public void ALogoBackAtOnceEndsTheFilm(int returns, double ends)
        => Assert.Equal((ends, Logo), End(Logoed(second => (second >= 50 && second < returns) || second is >= 72 and < 130)));

    [Fact(DisplayName = "BR-CD-038: a logo still on as the line starts and missed for a second has not returned")]
    public void ALogoMissedForASecondHasNotReturned()
        => Assert.Equal((100, Caption), End(Logoed(second => second is 61 or >= 70 and < 130)));

    [Theory(DisplayName = "BR-CD-038: a film ends in the silence of at least half a second that starts within four seconds of its line's end, its middle no more than 0.2 of a second before it")]
    [InlineData(102, 0.52, 102, Silence)]
    [InlineData(102, 0.48, 100, Caption)]
    [InlineData(104.5, 1, 104.5, Silence)]
    [InlineData(104.52, 1, 100, Caption)]
    [InlineData(99.8, 0.6, 99.8, Silence)]
    [InlineData(99.78, 0.6, 100, Caption)]
    public void AFilmEndsInASilence(double at, double lasting, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(Gone(60, 130).QuietAround(at, lasting)));

    [Theory(DisplayName = "BR-CD-038: in the silence a film ends at the change of the picture of at least 20, and without one in the silence's middle")]
    [InlineData(20, 102.4)]
    [InlineData(19, 102)]
    public void AFilmEndsAtTheChangeInTheSilence(byte change, double ends)
        => Assert.Equal((ends, Silence), End(Gone(60, 130).QuietAround(102, 1).Changing(102.4, change)));

    [Theory(DisplayName = "BR-CD-038: a film ends where adverts start from 0.3 of a second before the end of its line to 1.5 seconds after it")]
    [InlineData(101.5, 101.5, Adverts)]
    [InlineData(101.52, 100, Caption)]
    [InlineData(99.7, 99.7, Adverts)]
    [InlineData(99.68, 100, Caption)]
    public void AFilmEndsWhereAdvertsStart(double at, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(WithAdverts(Gone(60, 200), at)));

    [Theory(DisplayName = "BR-CD-038: the earliest end is taken, and of those less than 0.6 of a second after it the logo's before the silence's before the adverts'")]
    [InlineData(101, 101.55, 101.55, Logo)]
    [InlineData(101, 101.6, 101, Silence)]
    [InlineData(101.55, 101, 101, Logo)]
    public void TheEarliestEndIsTaken(double silence, double cut, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(Gone(60, 102).QuietAround(silence, 0.6).Changing(cut, 90)));

    [Theory(DisplayName = "BR-CD-038: of a silence and adverts starting less than 0.6 of a second apart the silence is the end")]
    [InlineData(100.78, 100.2, 100.78, Silence)]
    [InlineData(100.8, 100.2, 100.2, Adverts)]
    public void ASilenceComesBeforeAdverts(double silence, double adverts, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(WithAdverts(Gone(60, 200), adverts).QuietAround(silence, 0.6)));

    [Theory(DisplayName = "BR-CD-038: nobody speaks in a film: told by the logo or by its line it ends 1.5 seconds before the next line of words, as a voice starts before its words are shown")]
    [InlineData(103.5, 102, Logo)]
    [InlineData(103.4, 101.9, Logo)]
    [InlineData(102, 100.5, Logo)]
    [InlineData(101.9, 100, Caption)]
    [InlineData(101.4, 99.9, Caption)]
    [InlineData(100, 98.5, Caption)]
    public void AFilmEndsBeforeTheNextWords(double words, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(Gone(60, 102).Changing(102, 90), words));

    [Theory(DisplayName = "BR-CD-038: a film ends in a silence that began 1.5 seconds before the next line of words, and in a later one it ends those 1.5 seconds before the words")]
    [InlineData(103, 102, Silence)]
    [InlineData(102.95, 101.45, Silence)]
    [InlineData(102, 100.5, Silence)]
    [InlineData(101.9, 100, Caption)]
    public void NobodySpeaksInASilence(double words, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(Gone(60, 130).QuietAround(102, 1), words));

    [Theory(DisplayName = "BR-CD-038: a film goes on after its line only while the sound dies away: it ends 0.3 of a second before the next sound, and at its line's end when that comes at once")]
    [InlineData(102.3, 102, Logo)]
    [InlineData(102.2, 101.9, Logo)]
    [InlineData(101, 100.7, Logo)]
    [InlineData(100.2, 100, Logo)]
    [InlineData(100, 100, Logo)]
    public void AFilmEndsBeforeTheNextSound(double sound, double ends, SongEdgeCue cue)
        => Assert.Equal((ends, cue), End(Gone(60, 102).Changing(102, 90).Quiet(sound, 110, SyntheticReadings.Loud)));

    [Fact(DisplayName = "BR-CD-038: a sound between its line and the silence or the adverts a film would end at is left out of the film")]
    public void ASoundBeforeTheEndIsLeftOut()
    {
        Assert.Equal((100.1, Silence), End(Gone(60, 130).Quiet(100.4, 101, SyntheticReadings.Loud).QuietAround(102, 1)));
        Assert.Equal((100.1, Adverts), End(WithAdverts(Gone(60, 200).Quiet(100.4, 101, SyntheticReadings.Loud), 101.4)));
    }

    [Fact(DisplayName = "BR-CD-038: a film ends where adverts start however soon their sound does")]
    public void TheSoundOfAdvertsIsTheirOwn()
        => Assert.Equal((101.4, Adverts), End(WithAdverts(Gone(60, 200).Quiet(101.4, 110, SyntheticReadings.Loud), 101.4)));

    [Theory(DisplayName = "BR-CD-038: a line of a song starting within four seconds, with no end found before it, belongs to the same film")]
    [InlineData(104, true)]
    [InlineData(104.05, false)]
    public void TheNextLineOfASongGoesOn(double song, bool goesOn)
        => Assert.Equal(goesOn, Edges(Gone(60, 130)).EndOf(Seconds(60), Seconds(100), null, Seconds(song)) is null);

    [Fact(DisplayName = "BR-CD-038: a line of a song after the logo's return, a silence or the start of adverts is another film's")]
    public void TheNextLineOfASongAfterAnEndIsAnother()
    {
        SyntheticReadings silent = Gone(60, 130).QuietAround(102, 1);

        Assert.Null(Edges(silent).EndOf(Seconds(60), Seconds(100), null, Seconds(101.5)));
        Assert.Equal(Seconds(102), Edges(silent).EndOf(Seconds(60), Seconds(100), null, Seconds(101.55))?.At);
        Assert.Equal(Seconds(102), Edges(Gone(60, 102).Changing(102, 90)).EndOf(Seconds(60), Seconds(100), null, Seconds(102.5))?.At);
        Assert.Equal(Seconds(100), Edges(Gone(60, 102)).EndOf(Seconds(60), Seconds(100), null, Seconds(102.5))?.At);
        Assert.Equal(Seconds(101), Edges(WithAdverts(Gone(60, 200), 101)).EndOf(Seconds(60), Seconds(100), null, Seconds(101.5))?.At);
        Assert.Equal(Seconds(88.4), Edges(Gone(60, 90)).EndOf(Seconds(60), Seconds(100), null, Seconds(100.5))?.At);
    }

    [Theory(DisplayName = "BR-CD-038: a film starts at the change of at least 35 the logo left with, up to 0.3 of a second before its line")]
    [InlineData(60, 59.7, 35, 59.7, Logo)]
    [InlineData(60, 59.7, 34, 60.5, Caption)]
    [InlineData(60, 59.65, 35, 60.5, Caption)]
    [InlineData(58, 58, 35, 60.5, Caption)]
    public void AFilmStartsAsTheLogoLeaves(int leaves, double changes, byte change, double starts, SongEdgeCue cue)
        => Assert.Equal((starts, cue), Start(Gone(leaves, 110).Changing(changes, change)));

    [Theory(DisplayName = "BR-CD-038: while the logo is still on as the line starts, in two of the three seconds around it, a film starts when the logo leaves: at the change of the picture, or a second after the first second without it")]
    [InlineData(70, 70, 35, 70)]
    [InlineData(70, 70, 34, 71)]
    [InlineData(61, 61, 35, 61)]
    public void AFilmWaitsForTheLogoToLeave(int leaves, double changes, byte change, double starts)
        => Assert.Equal((starts, Logo), Start(Gone(leaves, 110).Changing(changes, change)));

    [Fact(DisplayName = "BR-CD-038: once the logo is off as the line starts, it is not waited for though it leaves again later")]
    public void ALogoThatIsOffIsNotWaitedFor()
        => Assert.Equal((60.5, Caption), Start(Logoed(second => second is >= 40 and < 70 or >= 75 and < 110).Changing(75, 90)));

    [Theory(DisplayName = "BR-CD-038: a logo still on as the line starts has left when four seconds in a row are without it, however often it was missed before, and no film starts earlier")]
    [InlineData(new[] { 72 }, new int[0], 74)]
    [InlineData(new[] { 74 }, new int[0], 70)]
    [InlineData(new[] { 72, 73 }, new int[0], 75)]
    [InlineData(new int[0], new[] { 67 }, 70)]
    [InlineData(new int[0], new[] { 66, 67 }, 70)]
    [InlineData(new int[0], new[] { 60, 62, 64, 66, 68 }, 70)]
    public void AFilmDoesNotStartBeforeTheLogoHasLeft(int[] shownAgain, int[] missedBefore, double starts)
        => Assert.Equal((starts, Logo), Start(Logoed(second => (second is >= 70 and < 110 && !shownAgain.Contains(second)) || missedBefore.Contains(second)).Changing(70, 90)));

    [Theory(DisplayName = "BR-CD-038: a logo that was off for a moment before the line starts leaves only when three of the four seconds before showed it")]
    [InlineData(new[] { 57 }, 59.8, Logo)]
    [InlineData(new[] { 57, 58 }, 60.6, Caption)]
    public void ALogoSeenForAMomentDoesNotLeave(int[] missed, double starts, SongEdgeCue cue)
        => Assert.Equal((starts, cue), Start(Logoed(second => second is >= 60 and < 110 || missed.Contains(second)).Changing(59.8, 90), from: 60.1));

    [Fact(DisplayName = "BR-CD-038: a logo still on as the line starts that never leaves, or leaves in the last three seconds of the line, leaves no film")]
    public void ALogoThatNeverLeavesLeavesNoFilm()
    {
        Assert.Null(Found(Logoed(second => second is >= 60 and < 110 && second % 2 is 0)));
        Assert.Null(Found(Gone(98, 130)));
        Assert.Equal((98, Logo), Start(Gone(97, 130)));
    }

    [Theory(DisplayName = "BR-CD-038: a line has a film when the logo is gone from at least 60% of its seconds from where it left, read 0.6 of a second away from both ends")]
    [InlineData(60, 85, true)]
    [InlineData(60, 84, false)]
    [InlineData(80, 93, true)]
    [InlineData(80, 92, false)]
    public void TheLogoIsGoneFromMostOfTheLine(int leaves, int returns, bool film)
        => Assert.Equal(film, Found(Gone(leaves, returns)) is not null);

    [Theory(DisplayName = "BR-CD-038: a film starts in the silence of at least 0.8 of a second that lasts until 0.3 of a second before its line, and whose middle lies no more than half a second after it")]
    [InlineData(59.3, 0.8, 59.3, Silence)]
    [InlineData(59.4, 0.76, 60.5, Caption)]
    [InlineData(59.28, 0.8, 60.5, Caption)]
    [InlineData(58.2, 3, 58.2, Silence)]
    [InlineData(60.5, 0.8, 60.5, Silence)]
    [InlineData(60.52, 0.8, 60.5, Caption)]
    public void AFilmStartsInASilence(double at, double lasting, double starts, SongEdgeCue cue)
        => Assert.Equal((starts, cue), Start(Gone(60, 110).QuietAround(at, lasting)));

    [Fact(DisplayName = "BR-CD-038: of two silences a film could start in the later one is its start, however near their changes are")]
    public void TheLaterSilenceIsTheStart()
        => Assert.Equal((59.85, Silence), Start(Gone(50, 110).QuietAround(59.4, 0.8).QuietAround(60.3, 0.8).Changing(59.75, 90).Changing(59.85, 30)));

    [Fact(DisplayName = "BR-CD-038: in the silence a film starts at the change of the picture")]
    public void AFilmStartsAtTheChangeInTheSilence()
        => Assert.Equal((59.2, Silence), Start(Gone(60, 110).QuietAround(59.4, 0.8).Changing(59.2, 20)));

    [Theory(DisplayName = "BR-CD-038: a film starts where adverts end from 0.3 of a second before its line to 0.3 of a second after it")]
    [InlineData(60.3, 60.3, Adverts)]
    [InlineData(60.32, 60.5, Caption)]
    [InlineData(59.7, 59.7, Adverts)]
    [InlineData(59.68, 60.5, Caption)]
    public void AFilmStartsWhereAdvertsEnd(double at, double starts, SongEdgeCue cue)
        => Assert.Equal((starts, cue), Start(WithAdverts(Gone(20, 110), at - 30)));

    [Theory(DisplayName = "BR-CD-038: the latest start is taken, and of those less than 0.6 of a second before it the logo's before the silence's")]
    [InlineData(60.3, 59.75, 59.75, Logo)]
    [InlineData(60.36, 59.75, 60.36, Silence)]
    [InlineData(59.4, 60, 60, Logo)]
    public void TheLatestStartIsTaken(double silence, double cut, double starts, SongEdgeCue cue)
        => Assert.Equal((starts, cue), Start(Gone((int)Math.Ceiling(cut), 110).QuietAround(silence, 0.8).Changing(cut, 90)));

    [Theory(DisplayName = "BR-CD-038: nobody speaks in a film: it starts half a second after its line whenever the words before it ended")]
    [InlineData(20, 60.5)]
    [InlineData(59.5, 60.5)]
    [InlineData(60, 60.5)]
    public void AFilmStartsAfterTheWordsBefore(double words, double starts)
        => Assert.Equal((starts, Caption), Start(Gone(60, 110), words));

    [Theory(DisplayName = "BR-CD-038: a film starting as the logo leaves starts half a second after the words before it at the earliest, and is not looked for before they end")]
    [InlineData(59.2, 59.7)]
    [InlineData(59.4, 59.9)]
    [InlineData(59.7, 60.2)]
    [InlineData(59.75, 60.5)]
    public void AFilmStartingAsTheLogoLeavesFollowsTheWords(double words, double starts)
        => Assert.Equal(starts, Start(Gone(60, 110).Changing(59.7, 90), words).At);

    [Fact(DisplayName = "BR-CD-038: a film starts in a silence after the words before it, however soon after them")]
    public void AFilmStartsInASilenceAfterTheWords()
    {
        SyntheticReadings readings = Gone(60, 110).QuietAround(59.4, 0.8);

        Assert.Equal((59.4, Silence), Start(readings, 59.4));
        Assert.Equal((60.5, Caption), Start(readings, 59.45));
    }

    [Fact(DisplayName = "nothing is found without readings, the logo and what lies around")]
    public void NothingIsFoundWithoutWhatItReads()
    {
        SegmentEvidence evidence = Gone(60, 110).Evidence();
        ThemeSurroundings around = Surroundings(evidence, Documentary);

        Assert.Throws<ArgumentNullException>(() => new SongEdges(null!, around.Logo!, around));
        Assert.Throws<ArgumentNullException>(() => new SongEdges(evidence, null!, around));
        Assert.Throws<ArgumentNullException>(() => new SongEdges(evidence, around.Logo!, null!));
    }

    private static SegmentContext Documentary { get; } = Context(genres: [new ProgrammeGenre(8, 0)]);

    private static SyntheticReadings Logoed(Func<int, bool> gone) => Readings.Corners(SyntheticCorners.Drawn((int)Length, SyntheticCorners.TopRight, second => !gone(second), 1)).Quiet(100, 110, SyntheticReadings.DiedAway);

    private static SyntheticReadings Gone(int from, int to) => Logoed(second => second >= from && second < to);

    private static SyntheticReadings WithAdverts(SyntheticReadings readings, double at)
        => readings.QuietAround(at, 0.44).QuietAround(at + 15, 0.44).QuietAround(at + 30, 0.44);

    private static SongEdges Edges(SyntheticReadings readings)
    {
        SegmentEvidence evidence = readings.Evidence();
        ThemeSurroundings around = Surroundings(evidence, Documentary);

        return new SongEdges(evidence, around.Logo!, around);
    }

    private static (double At, SongEdgeCue Cue) End(SyntheticReadings readings, double? words = null)
        => Told(Edges(readings).EndOf(Seconds(60), Seconds(100), words is { } at ? Seconds(at) : null, null)!);

    private static (double At, SongEdgeCue Cue) Start(SyntheticReadings readings, double? words = null, double from = 60) => Told(Found(readings, words, from)!);

    private static SongEdge? Found(SyntheticReadings readings, double? words = null, double from = 60)
        => Edges(readings).StartOf(Seconds(from), Seconds(100), words is { } at ? Seconds(at) : null);

    private static (double At, SongEdgeCue Cue) Told(SongEdge edge) => (Math.Round(edge.At.TotalSeconds, 3), edge.Cue);

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);
}
