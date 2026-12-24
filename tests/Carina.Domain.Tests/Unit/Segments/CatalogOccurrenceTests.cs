using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class CatalogOccurrenceTests
{
    private static readonly DateTime Evening = new(2026, 10, 5, 10, 0, 0, DateTimeKind.Utc);

    private static readonly SoundSpan Stretch = new(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615));

    [Fact(DisplayName = "a stretch found copies the station, series and recording start from the copy of its programme")]
    public void AStretchCopiesItsProgramme()
    {
        CatalogEntryId entry = CatalogEntryId.New();
        RecordingId recording = RecordingId.New();
        ProgrammeCopy programme = Copy("架空の物語 #3", "架空の物語");

        CatalogOccurrence occurrence = CatalogOccurrence.Found(entry, recording, Stretch, programme, 0.12, Evening.AddDays(1));

        Assert.Equal(0, occurrence.Id);
        Assert.Equal(entry, occurrence.EntryId);
        Assert.Equal(recording, occurrence.RecordingId);
        Assert.Equal(Stretch.Starts, occurrence.StartsAt);
        Assert.Equal(Stretch.Ends, occurrence.EndsAt);
        Assert.Equal(new NetworkId(1), occurrence.NetworkId);
        Assert.Equal(new ServiceId(2), occurrence.ServiceId);
        Assert.Equal("架空の物語", occurrence.SeriesName);
        Assert.Equal(Evening.AddMinutes(-1), occurrence.RecordingStartedAt);
        Assert.Equal(0.12f, occurrence.BitErrorRate);
        Assert.Null(occurrence.KindOverride);
        Assert.Equal(Evening.AddDays(1), occurrence.MatchedAt);
    }

    [Theory(DisplayName = "BR-CD-011: a stretch found keeps the series name its programme's name is read to hold now, whatever its copy kept")]
    [InlineData("架空の物語 第3話「架空の副題」", null, "架空の物語")]
    [InlineData("TVアニメ「架空の物語」 #3", "TVアニメ", "TVアニメ「架空の物語」")]
    public void AStretchFoundIsNamedByItsProgrammesName(string name, string? kept, string series)
    {
        CatalogOccurrence occurrence = CatalogOccurrence.Found(CatalogEntryId.New(), RecordingId.New(), Stretch, Copy(name, kept), 0, Evening);

        Assert.Equal(series, occurrence.SeriesName);
    }

    [Fact(DisplayName = "a stretch ends after it starts, at no time before the recording's own zero, and agrees to within three tenths")]
    public void AStretchIsBounded()
    {
        ProgrammeCopy programme = Copy("架空の物語", "架空の物語");

        Assert.Throws<ArgumentException>(() => Found(new SoundSpan(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10)), programme, 0));
        Assert.Throws<ArgumentException>(() => Found(new SoundSpan(TimeSpan.FromSeconds(-1), TimeSpan.FromSeconds(10)), programme, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Found(Stretch, programme, 0.31));
        Assert.Throws<ArgumentOutOfRangeException>(() => Found(Stretch, programme, -0.01));
    }

    [Fact(DisplayName = "a kept stretch has an identity of its own")]
    public void AKeptStretchHasAnIdentity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Rehydrated(0));

        Assert.Equal(7, Rehydrated(7).Id);
    }

    [Fact(DisplayName = "the stretch tells series linking which recording, station, series and start it stands for")]
    public void TheStretchIsASeriesMember()
    {
        CatalogOccurrence occurrence = Found(Stretch, Copy("架空の物語 #3", "架空の物語"), 0);

        Assert.Equal(
            new SeriesMember(occurrence.RecordingId, new NetworkId(1), new ServiceId(2), "架空の物語", Evening.AddMinutes(-1)),
            occurrence.Member);
    }

    [Fact(DisplayName = "BR-CD-011: a series name kept by the rule before subtitles went is made again, when found and when kept")]
    public void ASeriesNameKeptByAnEarlierRuleIsMadeAgain()
    {
        const string KeptBefore = "アニメ 架空の忍者「架空の段」";
        CatalogOccurrence found = Found(Stretch, Copy("アニメ 架空の忍者「架空の段」[字]", KeptBefore), 0);
        CatalogOccurrence kept = CatalogOccurrence.Rehydrate(
            3,
            CatalogEntryId.New(),
            RecordingId.New(),
            Stretch.Starts,
            Stretch.Ends,
            new NetworkId(1),
            new ServiceId(2),
            KeptBefore,
            Evening,
            0.1f,
            null,
            Evening);

        Assert.Equal("アニメ 架空の忍者", found.SeriesName);
        Assert.Equal(KeptBefore, kept.SeriesName);
        Assert.Equal("アニメ 架空の忍者", kept.Member.SeriesName);
    }

    private static CatalogOccurrence Found(SoundSpan span, ProgrammeCopy programme, double bitErrorRate)
        => CatalogOccurrence.Found(CatalogEntryId.New(), RecordingId.New(), span, programme, bitErrorRate, Evening);

    private static CatalogOccurrence Rehydrated(long id)
        => CatalogOccurrence.Rehydrate(
            id,
            CatalogEntryId.New(),
            RecordingId.New(),
            Stretch.Starts,
            Stretch.Ends,
            new NetworkId(1),
            new ServiceId(2),
            "架空の物語",
            Evening,
            0.1f,
            SegmentKind.Break,
            Evening);

    private static ProgrammeCopy Copy(string name, string? seriesName)
        => new(
            new NetworkId(1),
            new ServiceId(2),
            Evening,
            Evening.AddMinutes(30),
            Evening.AddMinutes(-1),
            name,
            [],
            [],
            null,
            AudioMode.Stereo,
            seriesName);
}
