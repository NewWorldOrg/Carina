using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SongsElsewhereTests
{
    private const double Starts = 60;

    private const double Ends = 100;

    private const int Narrator = 20;

    [Theory(DisplayName = "BR-CD-038: a song is found by its sound where another episode plays it, over other pictures, however much later or earlier that is")]
    [InlineData(0)]
    [InlineData(45.5)]
    [InlineData(-37.4)]
    [InlineData(300)]
    public void ASongIsFoundByItsSound(double later)
    {
        EpisodeShowing found = Assert.Single(Of(Readings, Playing(later)));

        Assert.Equal(later, found.Film.Later.TotalSeconds, 0.02);
        Assert.Equal((Starts, Ends), (found.Film.Starts.TotalSeconds, found.Film.Ends.TotalSeconds));
    }

    [Fact(DisplayName = "BR-CD-038: an episode without the song is left out, and the others are not")]
    public void AnEpisodeWithoutTheSongIsLeftOut()
    {
        Assert.Empty(Of(Readings, Recorded(Another)));
        Assert.Empty(Of(Readings));
        Assert.Equal(20, Assert.Single(Of(Readings, Recorded(Another), Playing(20))).Film.Later.TotalSeconds, 0.02);
    }

    [Theory(DisplayName = "BR-CD-038: a song is the same one when at least half of its seconds sound alike, so what is said over the rest is told from it")]
    [InlineData(20, true)]
    [InlineData(21, false)]
    public void HalfOfTheSongSoundsAlike(int spoken, bool found)
        => Assert.Equal(found, Of(Readings.Talking(Starts, Starts + spoken, Narrator), Playing(45)).Count is 1);

    [Theory(DisplayName = "BR-CD-038: a song is looked for in the part of the other episode its kind lies in")]
    [InlineData(SegmentKind.Opening, 0, true)]
    [InlineData(SegmentKind.Ending, 0, false)]
    [InlineData(SegmentKind.Opening, 1600, false)]
    [InlineData(SegmentKind.Ending, 1600, true)]
    public void ASongIsLookedForInItsPart(SegmentKind kind, double later, bool found)
        => Assert.Equal(found, SongsElsewhere.Of(Readings.Evidence(), Song with { Kind = kind }, [Playing(later)]).Count is 1);

    [Fact(DisplayName = "BR-CD-038: the same episode recorded again tells nothing, as it has the same words over the song")]
    public void TheSameEpisodeTellsNothing()
        => Assert.Empty(Of(Readings, Recorded(Readings)));

    [Fact(DisplayName = "BR-CD-038: an episode or a recording whose sound was not kept over the song tells nothing")]
    public void WithoutItsSoundNothingIsFound()
    {
        SegmentEvidence whole = Readings.Evidence();
        SegmentEvidence silent = SegmentEvidence.Of(whole.Length, whole.Loudness, whole.Fingerprints[..SegmentMatcher.FrameAt(TimeSpan.FromSeconds(80))], [], [], [], [], []);

        Assert.Empty(Of(Readings, Playing(0) with { Fingerprints = ReadOnlyMemory<uint>.Empty }));
        Assert.Empty(Of(Readings, Playing(0) with { Fingerprints = Playing(0).Fingerprints[..SegmentMatcher.FrameAt(TimeSpan.FromSeconds(80))] }));
        Assert.Empty(SongsElsewhere.Of(silent, Song, [Playing(0)]));
    }

    [Fact(DisplayName = "nothing is found without readings, a song and episodes")]
    public void NothingIsFoundWithoutWhatItReads()
    {
        Assert.Throws<ArgumentNullException>(() => SongsElsewhere.Of(null!, Song, []));
        Assert.Throws<ArgumentNullException>(() => SongsElsewhere.Of(Readings.Evidence(), null!, []));
        Assert.Throws<ArgumentNullException>(() => SongsElsewhere.Of(Readings.Evidence(), Song, null!));
    }

    private static ThemePlace Song => new(SegmentKind.Opening, TimeSpan.FromSeconds(Starts), TimeSpan.FromSeconds(Ends));

    private static SyntheticReadings Another => Readings.Showing(0, Length, AnotherFilm);

    private static OtherEpisode Playing(double later) => Recorded(Another.Sounding(Starts + later, Ends + later, 0, Starts));

    private static IReadOnlyList<EpisodeShowing> Of(SyntheticReadings here, params OtherEpisode[] others) => SongsElsewhere.Of(here.Evidence(), Song, others);
}
