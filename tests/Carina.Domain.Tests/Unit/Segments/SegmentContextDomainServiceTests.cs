using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentContextDomainServiceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Now = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);

    private readonly CatalogShelf catalog = new();

    private SegmentContextDomainService Service => new(catalog);

    [Fact(DisplayName = "BR-CD-007: the catalog's stretches heard in the recording are read with their entry, and a stretch whose entry is gone, or heard in another recording, is not")]
    public async Task TheStretchesHeardAreReadWithTheirEntry()
    {
        LearningExtraction judged = Record();
        CatalogEntry entry = CatalogEntry.Rehydrate(
            CatalogEntryId.New(), CatalogKind.Cm, 0.9, CatalogDecision.Pattern, TimeSpan.FromSeconds(15), CatalogFingerprint.Write([1, 2, 3, 4]), 2, 2, 1, Now.AddDays(-7), Now, Now, CatalogKinds.Version);

        catalog.Entries.Add(entry);
        catalog.Occurrences.AddRange(
        [
            CatalogOccurrence.Found(entry.Id, judged.RecordingId, new SoundSpan(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615)), judged.Programme, 0.05, Now),
            CatalogOccurrence.Found(CatalogEntryId.New(), judged.RecordingId, new SoundSpan(TimeSpan.FromSeconds(900), TimeSpan.FromSeconds(915)), judged.Programme, 0.05, Now),
            CatalogOccurrence.Found(entry.Id, RecordingId.New(), new SoundSpan(TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(315)), judged.Programme, 0.05, Now),
        ]);

        CatalogHeard heard = Assert.Single((await Service.OfAsync(judged, Cancel)).Catalog);

        Assert.Equal(
            (TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615), (SegmentKind?)SegmentKind.Break, (double?)0.9),
            (heard.Starts, heard.Ends, heard.Kind, heard.Confidence));
    }

    [Fact(DisplayName = "a recording nothing was heard in keeps what its programme tells, and no entry is asked for")]
    public async Task ARecordingNothingWasHeardInKeepsItsProgramme()
    {
        SegmentContext context = await Service.OfAsync(Record(), Cancel);

        Assert.Empty(context.Catalog);
        Assert.Equal((TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(31), true), (context.ProgrammeStarts, context.ProgrammeEnds, context.IsAnime));
        Assert.Equal(0, catalog.EntriesAsked);
        await Assert.ThrowsAsync<ArgumentNullException>(() => Service.OfAsync(null!, Cancel));
    }

    private static LearningExtraction Record()
        => LearningExtraction.Rehydrate(
            RecordingId.New(),
            LearningExtractionState.Done,
            ExtractionVersion.Current,
            TimeSpan.FromMinutes(32),
            [],
            null,
            null,
            0,
            new ProgrammeCopy(
                new NetworkId(40_001),
                new ServiceId(60_001),
                Now,
                Now.AddMinutes(30),
                Now.AddMinutes(-1),
                "架空の番組",
                [new ProgrammeGenre(7, 0)],
                [],
                null,
                AudioMode.Stereo,
                null),
            Now,
            Now.AddMinutes(31));
}
