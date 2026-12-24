using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentContextTests
{
    private static readonly DateTime Started = new(2026, 10, 5, 12, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "the copy of the programme gives the genres and the guide's start and end in the recording's own time")]
    public void TheProgrammeCopyGivesTheContext()
    {
        ProgrammeCopy programme = new(
            new NetworkId(32736),
            new ServiceId(1024),
            Started.AddMinutes(1),
            Started.AddMinutes(31),
            Started,
            "架空の物語 #3",
            [new ProgrammeGenre(7, 0)],
            [],
            3,
            AudioMode.Stereo,
            null);

        SegmentContext context = SegmentContext.Of(programme, []);

        Assert.Equal(TimeSpan.FromMinutes(1), context.ProgrammeStarts);
        Assert.Equal(TimeSpan.FromMinutes(31), context.ProgrammeEnds);
        Assert.Equal(7, Assert.Single(context.Genres).Kind);
    }

    [Fact(DisplayName = "a programme that ends before it starts is refused, and an end not known is left unknown")]
    public void AProgrammeEndsAfterItStarts()
    {
        Assert.Throws<ArgumentException>(() => new SegmentContext(
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(60),
            [],
            []));
        Assert.Null(new SegmentContext(TimeSpan.FromSeconds(60), null, [], []).ProgrammeEnds);
    }

    [Fact(DisplayName = "BR-CD-029: a context without other episodes knows neither their openings and endings nor their pictures, and keeps everything else")]
    public void AContextMayKnowNoOtherEpisode()
    {
        CatalogHeard advert = new(TimeSpan.FromSeconds(700), TimeSpan.FromSeconds(715), SegmentKind.Break, 0.9);
        CatalogHeard untold = new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(25), null, null);
        CatalogHeard opening = new(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(140), SegmentKind.Opening, 0.8);
        CatalogHeard ending = new(TimeSpan.FromSeconds(1600), TimeSpan.FromSeconds(1680), SegmentKind.Ending, 0.8);
        SegmentContext context = new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(31), [new ProgrammeGenre(7, 0)], [advert, untold, opening, ending])
        {
            Others = [new OtherEpisode(ReadOnlyMemory<PlacedFrame>.Empty, ReadOnlyMemory<uint>.Empty, [], new ProgrammeSpan(TimeSpan.Zero, TimeSpan.FromMinutes(30)))],
        };

        SegmentContext alone = context.WithoutOtherEpisodes();

        Assert.Equal([untold, advert], alone.Catalog);
        Assert.Empty(alone.Others);
        Assert.Equal((context.ProgrammeStarts, context.ProgrammeEnds), (alone.ProgrammeStarts, alone.ProgrammeEnds));
        Assert.Equal(context.Genres, alone.Genres);
    }
}
