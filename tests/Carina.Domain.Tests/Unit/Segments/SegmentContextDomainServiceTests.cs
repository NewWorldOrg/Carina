using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentContextDomainServiceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Now = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);

    private static readonly LearningDataGap Lost = new(TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(4));

    private readonly CatalogShelf catalog = new();

    private readonly EpisodesHeld episodes = new();

    private readonly HeldHeardWords words = new();

    private readonly HeldSponsorSightings sightings = new();

    private SegmentContextDomainService Service => new(catalog, episodes, episodes, words, sightings);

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

    [Fact(DisplayName = "BR-CD-022: the pictures and the sound of the two episodes before and the two after come along, with where the programme lies in each and what was lost, whether a sound of theirs is known or not")]
    public async Task TheEpisodesAroundComeAlong()
    {
        LearningExtraction[] season = [.. Enumerable.Range(1, 6).Select(number => Record($"架空の物語 第{number}話", 7 * number))];

        Hold([.. season, Record("別の番組", 21)]);

        IReadOnlyList<OtherEpisode> others = (await Service.OfAsync(season[2], Cancel)).Others;

        Assert.Equal([1, 2, 4, 5], others.Select(other => (int)other.Frames.Span[0].Light.Brightness));
        Assert.Equal([1u, 2, 4, 5], others.Select(other => other.Fingerprints.Span[0]));
        Assert.All(others, other => Assert.Equal([Lost], other.Gaps));
        Assert.All(others, other => Assert.Equal(new ProgrammeSpan(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(31)), other.Programme));
        Assert.All(episodes.Read, read => Assert.Equal([LearningDataKind.FrameLights, LearningDataKind.SoundFingerprints], read.Kinds));
        Assert.Equal((season[2].RecordingId, season[2].Programme.RecordingStartedAt, EpisodesAround.Within), episodes.AskedAround);
    }

    [Fact(DisplayName = "BR-CD-022: another recording of the same episode does not come along")]
    public async Task AnotherRecordingOfTheEpisodeStaysAway()
    {
        LearningExtraction[] recorded = [Record("架空の物語 第1話", 7), Record("架空の物語 第1話", 9), Record("架空の物語 第2話", 14)];

        Hold(recorded);

        Assert.Equal([3], (await Service.OfAsync(recorded[0], Cancel)).Others.Select(other => (int)other.Frames.Span[0].Light.Brightness));
    }

    [Fact(DisplayName = "BR-CD-022: an episode whose pictures were not kept stays away, and no pictures are read of other programmes")]
    public async Task AnEpisodeWithoutPicturesStaysAway()
    {
        LearningExtraction[] recorded = [Record("架空の物語 第1話", 7), Record("架空の物語 第2話", 14), Record("別の番組", 15)];

        Hold(recorded);
        episodes.Lose(recorded[1]);

        Assert.Empty((await Service.OfAsync(recorded[0], Cancel)).Others);
        Assert.Equal([recorded[1].RecordingId], episodes.Read.Select(read => read.Recording));
    }

    [Fact(DisplayName = "BR-CD-022: a programme whose end the guide does not tell ends with its pictures")]
    public async Task AProgrammeWithoutAnEndEndsWithItsPictures()
    {
        LearningExtraction[] recorded = [Record("架空の物語 第1話", 7), Record("架空の物語 第2話", 14, minutes: null)];

        Hold(recorded);

        OtherEpisode other = Assert.Single((await Service.OfAsync(recorded[0], Cancel)).Others);

        Assert.Equal((TimeSpan.FromMinutes(1), other.Frames.Span[^1].At), (other.Programme.Starts, other.Programme.Ends));
    }

    [Fact(DisplayName = "BR-CD-032: what the model that last finished hearing the recording heard in it comes along with the name of its programme, the latest first, and what other models heard, or was heard and never finished, does not")]
    public async Task WhatWasHeardComesAlong()
    {
        LearningExtraction judged = Record();
        PlaceToHear place = new(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615), PlaceToHearReason.InAdverts);

        await words.KeepAsync(HeardWords.Of(judged.RecordingId, place, "a-model", "前の声", Now), Cancel);
        await words.KeepAsync(HeardWords.Of(judged.RecordingId, place, "a-model", "後の声", Now.AddMinutes(1)), Cancel);
        await words.KeepAsync(HeardWords.Of(judged.RecordingId, place, "another-model", "別の声", Now.AddMinutes(2)), Cancel);
        await words.KeepAsync(HeardWords.Of(RecordingId.New(), place, "a-model", "よその声", Now.AddMinutes(2)), Cancel);

        Assert.Empty((await Service.OfAsync(judged, Cancel)).Heard);

        await words.FinishAsync(RecordingHearing.Finished(judged.RecordingId, Now, "a-model", words.All(), 0, Now.AddMinutes(3)), Cancel);

        CommonLetterPairs common = CommonLetterPairs.Of(["次の番組"]);
        SegmentContext context = await Service.OfAsync(judged, Cancel) with { NextProgrammeName = "次の番組", CommonPairs = common };

        Assert.Equal(("架空の番組", "次の番組", "後の声"), (context.ProgrammeName, context.NextProgrammeName, context.TextAt(place)));
        Assert.Equal(["後の声", "前の声"], context.Heard.Select(heard => heard.Text));
        Assert.Equal((context.ProgrammeName, context.NextProgrammeName, 2), (context.WithoutOtherEpisodes().ProgrammeName, context.WithoutOtherEpisodes().NextProgrammeName, context.WithoutOtherEpisodes().Heard.Count));
        Assert.Same(common, context.WithoutOtherEpisodes().CommonPairs);

        await words.FinishAsync(RecordingHearing.Finished(judged.RecordingId, Now, "another-model", words.All(), 0, Now.AddMinutes(4)), Cancel);

        Assert.Equal(["別の声"], (await Service.OfAsync(judged, Cancel)).Heard.Select(heard => heard.Text));
    }

    [Fact(DisplayName = "BR-CD-037: where the letters of the sponsors were seen in the recording comes along, the latest look first")]
    public async Task WhatWasSeenComesAlong()
    {
        LearningExtraction judged = Record();
        PlaceToSee place = new(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615));

        await sightings.KeepAsync(SponsorSighting.Of(judged.RecordingId, place, 1, false, Now), Cancel);
        await sightings.KeepAsync(SponsorSighting.Of(judged.RecordingId, place, 2, true, Now.AddMinutes(1)), Cancel);
        await sightings.KeepAsync(SponsorSighting.Of(RecordingId.New(), place, 3, false, Now.AddMinutes(2)), Cancel);

        SegmentContext context = await Service.OfAsync(judged, Cancel);

        Assert.Equal([true, false], context.Seen.Select(seen => seen.ShowsSponsors));
        Assert.True(context.ShowsSponsorsAt(place));
    }

    private void Hold(LearningExtraction[] recorded)
    {
        foreach ((int at, LearningExtraction episode) in recorded.Index())
        {
            episodes.Hold(episode, (byte)(at + 1));
        }
    }

    private static LearningExtraction Record(string name = "架空の番組", int days = 0, int? minutes = 30)
        => LearningExtraction.Rehydrate(
            RecordingId.New(),
            LearningExtractionState.Done,
            ExtractionVersion.Current,
            TimeSpan.FromMinutes(32),
            [Lost],
            null,
            null,
            0,
            new ProgrammeCopy(
                new NetworkId(40_001),
                new ServiceId(60_001),
                Now.AddDays(days),
                minutes is { } lasting ? Now.AddDays(days).AddMinutes(lasting) : null,
                Now.AddDays(days).AddMinutes(-1),
                name,
                [new ProgrammeGenre(7, 0)],
                [],
                null,
                AudioMode.Stereo,
                null),
            Now,
            Now.AddMinutes(31));

    private sealed class EpisodesHeld : ICatalogWorklist, IDetectionWorklist
    {
        private readonly Dictionary<RecordingId, (LearningExtraction Record, LearningDataPart[] Pictures)> held = [];

        public (RecordingId Heard, DateTime StartedAt, TimeSpan Within)? AskedAround { get; private set; }

        public List<(RecordingId Recording, IReadOnlyCollection<LearningDataKind> Kinds)> Read { get; } = [];

        public void Hold(LearningExtraction record, byte brightness)
        {
            LearningDataChunk chunk = LearningDataChunk.Of(0, FrameClock.Of(30, 1, TimeSpan.Zero), [brightness], [], [], [new FrameLight(brightness, 0)], []);

            held[record.RecordingId] = (record, [LearningDataPart.Of(chunk, LearningDataKind.FrameLights), LearningDataPart.Of(chunk, LearningDataKind.SoundFingerprints)]);
        }

        public void Lose(LearningExtraction record) => held[record.RecordingId] = (record, []);

        public Task<IReadOnlyList<LearningExtraction>> AroundAsync(RecordingId heard, DateTime startedAt, TimeSpan within, CancellationToken cancellationToken)
        {
            AskedAround = (heard, startedAt, within);

            return Task.FromResult<IReadOnlyList<LearningExtraction>>([.. held.Values.Select(kept => kept.Record).Where(record => !record.RecordingId.Equals(heard))]);
        }

        public Task<IReadOnlyList<LearningDataPart>> PartsAsync(RecordingId recording, IReadOnlyCollection<LearningDataKind> kinds, CancellationToken cancellationToken)
        {
            Read.Add((recording, kinds));

            return Task.FromResult<IReadOnlyList<LearningDataPart>>(held[recording].Pictures);
        }

        public Task<LearningExtraction?> NextAsync(DateTime at, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LearningExtraction?> NextAsync(int versionInUse, IReadOnlyCollection<RecordingId> passedOver, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<RecordingId, ProgrammeCopy>> ProgrammesAsync(IReadOnlyCollection<RecordingId> recordings, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LearningExtraction>> RecordsAsync(IReadOnlyCollection<RecordingId> recordings, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SoundTrack> SoundAsync(RecordingId recording, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
