using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Segments;

[Trait("Category", "DbIntegration")]
public sealed class RecordingDetectionRepositoryTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private const int InUse = SegmentModelVersion.FirstNumber + 1;

    private static readonly DateTime Noon = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan HalfAnHour = TimeSpan.FromMinutes(30);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    private int nextEvent = 8_300;

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Context(scope).Set<RecordingDetection>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<Recording>().ExecuteDeleteAsync(Cancel);
        await Context(scope).Set<SegmentModelVersion>().Where(version => version.Number > SegmentModelVersion.FirstNumber).ExecuteDeleteAsync(Cancel);

        Assert.Equal(InUse, (await Versions(scope).AddAsync(null, Noon, Cancel)).Number);
    }

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "BR-CS-002: a detection made again takes the place of the only one its recording has, its version, the rules' version, its times, its stretches and where the programme starts included, and leaves the other recordings' alone")]
    public async Task ADetectionMadeAgainTakesThePlaceOfTheOneKept()
    {
        RecordingId recording = RecordingId.New();
        RecordingDetection another = Detection(RecordingId.New(), SegmentModelVersion.FirstNumber, WithABreak, Noon);
        RecordingDetection first = Detection(recording, SegmentModelVersion.FirstNumber, WithABreak, Noon, SegmentRules.Version - 1);
        RecordingDetection second = RecordingDetection.Rehydrate(
            recording,
            InUse,
            SegmentDetectionState.Discarded,
            [Span(0, 450, SegmentKind.Break, 1), Span(450, 900, SegmentKind.Opening, 0.62), Span(900, 1740.5, SegmentKind.Programme, null)],
            0.51,
            [TimeSpan.FromSeconds(450), TimeSpan.FromSeconds(900.12)],
            ExtractionVersion.Current.Number + 1,
            Noon.AddDays(1),
            Noon.AddDays(2),
            SegmentRules.Version + 1,
            TimeSpan.FromSeconds(12.35));
        RecordingDetection third = Detection(recording, SegmentModelVersion.FirstNumber, [Span(0, 1800, SegmentKind.Programme, 1)], Noon.AddDays(3));

        await KeepAsync(another);

        foreach (RecordingDetection made in new[] { first, second, third })
        {
            await KeepAsync(made);

            await AssertKeptAsync(made);
            await AssertKeptAsync(another);
            Assert.Equal(2, await CountAsync());
        }
    }

    [Fact(DisplayName = "BR-CS-002: a recording's detection is found whichever version made it, and none is found of a recording never detected")]
    public async Task ADetectionIsFoundWhicheverVersionMadeIt()
    {
        RecordingDetection before = Detection(RecordingId.New(), SegmentModelVersion.FirstNumber, WithABreak, Noon);
        RecordingDetection since = Detection(RecordingId.New(), InUse, WithABreak, Noon);
        await KeepAsync(before);
        await KeepAsync(since);

        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.Equal(InUse, (await Versions(scope).InUseAsync(Cancel)).Number);
        await AssertKeptAsync(before);
        await AssertKeptAsync(since);
        Assert.Null(await Detections(scope).FindAsync(RecordingId.New(), Cancel));
    }

    [Theory(DisplayName = "BR-CD-029: at each threshold the recordings counted for the breaks, and of the anime for the opening and the ending, are those the player offers to skip one in, those a learned model answered told apart")]
    [InlineData(0.5, 5, 3, 1, 3, 1)]
    [InlineData(0.6, 5, 3, 1, 3, 1)]
    [InlineData(0.61, 5, 2, 0, 3, 1)]
    [InlineData(0.87, 5, 2, 0, 3, 1)]
    [InlineData(0.9, 5, 2, 0, 2, 0)]
    public async Task TheRecordingsAreCountedAsThePlayerOffersToSkip(double threshold, int breaks, int openings, int learnedOpenings, int endings, int learnedEndings)
    {
        (bool IsAnime, RecordingDetection Detection)[] kept =
        [
            (true, await DetectedAsync(Anime, Opening(1), Break(1), Ending(1), Programme)),
            (true, await DetectedAsync(Anime, Opening(0.6), Break(1), Ending(0.87), Programme)),
            (true, await DetectedAsync([new ProgrammeGenre(5, 0), .. Anime], Opening(1), Programme, Ending(1), Programme)),
            (true, await DetectedAsync([new ProgrammeGenre(6, 2)], Programme, Break(1), Programme, Ending(1))),
            (true, await DetectedAsync(Anime, Programme)),
            (false, await DetectedAsync([new ProgrammeGenre(6, 0), new ProgrammeGenre(3, 2)], Opening(1), Break(1), Programme, Ending(1), Programme)),
            (false, await DetectedAsync([], Opening(1), Break(null), Programme)),
        ];

        SkippableRecordings counted = await CountSkippableAsync(threshold);

        Assert.Equal(
            new SkippableRecordings(7, breaks, new SkippableAnime(5, new SkippableThemes(openings, learnedOpenings), new SkippableThemes(endings, learnedEndings))),
            counted);
        Assert.Equal(
            (Offering(kept, SegmentKind.Break), OfAnime(SegmentKind.Opening), OfAnime(SegmentKind.Ending)),
            (counted.Breaks, counted.Anime.Openings.Recordings, counted.Anime.Endings.Recordings));

        int OfAnime(SegmentKind kind) => Offering(kept.Where(one => one.IsAnime), kind);

        int Offering(IEnumerable<(bool IsAnime, RecordingDetection Detection)> among, SegmentKind kind)
            => among.Count(one => PlaybackChapter
                .Of(SegmentStanding.Of(one.Detection).Played, PlaybackFileClock.AsItIs, threshold)
                .Any(chapter => chapter.Skippable && chapter.Stretch.Kind == kind));
    }

    [Fact(DisplayName = "BR-CD-029: a recording being written, one not detected yet and one whose detection was discarded are counted among the recordings and offer nothing, one detected by earlier rules offers what the player offers, and one thrown away is not counted")]
    public async Task WhatThePlayerHasNothingToOfferInIsStillARecording()
    {
        await RecordedAsync(ended: false);
        await RecordedAsync();
        await KeepAsync(Themes(await RecordedAsync(), SegmentDetectionState.Discarded, SegmentRules.Version));
        await KeepAsync(Themes(await RecordedAsync(), SegmentDetectionState.Marked, SegmentRules.Version - 1));
        RecordingId thrownAway = await RecordedAsync();
        await KeepAsync(Themes(thrownAway, SegmentDetectionState.Marked, SegmentRules.Version));
        await ThrowAwayAsync(thrownAway);

        Assert.Equal(
            new SkippableRecordings(4, 0, new SkippableAnime(4, new SkippableThemes(1, 0), new SkippableThemes(1, 1))),
            await CountSkippableAsync(0.5));
    }

    [Fact(DisplayName = "BR-CD-029: with no recording kept nothing is counted")]
    public async Task WithNothingKeptNothingIsCounted()
        => Assert.Equal(SkippableRecordings.None, await CountSkippableAsync(0.5));

    private static readonly ProgrammeGenre[] Anime = [new ProgrammeGenre(7, 0)];

    private static (SegmentKind Kind, double? Probability) Programme => (SegmentKind.Programme, null);

    private static (SegmentKind Kind, double? Probability) Opening(double probability) => (SegmentKind.Opening, probability);

    private static (SegmentKind Kind, double? Probability) Ending(double probability) => (SegmentKind.Ending, probability);

    private static (SegmentKind Kind, double? Probability) Break(double? probability) => (SegmentKind.Break, probability);

    private static IReadOnlyList<SegmentSpan> WithABreak
        => [Span(0, 300, SegmentKind.Programme, 1), Span(300, 390.25, SegmentKind.Break, 1), Span(390.25, 1800, SegmentKind.Programme, 0.93)];

    private static SegmentSpan Span(double starts, double ends, SegmentKind kind, double? probability)
        => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends), kind, probability);

    private static RecordingDetection Themes(RecordingId recording, SegmentDetectionState state, int rulesVersion)
        => RecordingDetection.Rehydrate(
            recording,
            SegmentModelVersion.FirstNumber,
            state,
            [Span(0, 90, SegmentKind.Opening, 1), Span(90, 1650, SegmentKind.Programme, 1), Span(1650, 1740, SegmentKind.Ending, 0.6), Span(1740, 1800, SegmentKind.Programme, 1)],
            0,
            [],
            ExtractionVersion.Current.Number,
            Noon,
            Noon,
            rulesVersion);

    private static RecordingDetection Detection(
        RecordingId recording,
        int modelVersion,
        IReadOnlyList<SegmentSpan> stretches,
        DateTime at,
        int rulesVersion = SegmentRules.Version)
        => RecordingDetection.Rehydrate(
            recording,
            modelVersion,
            stretches.Count is 1 ? SegmentDetectionState.NothingFound : SegmentDetectionState.Marked,
            stretches,
            0.05,
            [TimeSpan.FromSeconds(300)],
            ExtractionVersion.Current.Number,
            at.AddMinutes(-1),
            at,
            rulesVersion);

    private async Task<RecordingDetection> DetectedAsync(ProgrammeGenre[] genres, params (SegmentKind Kind, double? Probability)[] stretches)
    {
        RecordingDetection detection = Detection(
            await RecordedAsync(genres),
            InUse,
            [.. stretches.Select((stretch, at) => Span(at * 90, (at + 1) * 90, stretch.Kind, stretch.Probability))],
            Noon);
        await KeepAsync(detection);

        return detection;
    }

    private async Task<RecordingId> RecordedAsync(ProgrammeGenre[]? genres = null, bool ended = true)
    {
        RecordingId id = RecordingId.New();
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(40_004), new ServiceId(60_004), new EventId(++nextEvent), Noon),
            new OutputRoot("primary"),
            RecordingFileName.For(id, ".m2ts"),
            Noon,
            Noon + HalfAnHour,
            new ProgrammeSnapshot("架空の物語", string.Empty, string.Empty, genres ?? Anime, Noon, AudioMode.Stereo, ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            Noon);

        if (ended)
        {
            recording.Wrote(HalfAnHour);
            recording.Abort(Noon + HalfAnHour);
            recording.Settle(RecordingOutcome.Complete, 3_400_000, Noon + HalfAnHour);
        }

        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IRecordingRepository>().AddAsync(recording, Cancel);

        return id;
    }

    private async Task ThrowAwayAsync(RecordingId recording)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.Equal(1, await Context(scope).Set<Recording>().Where(kept => kept.Id == recording).ExecuteDeleteAsync(Cancel));
    }

    private async Task KeepAsync(RecordingDetection detection)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Detections(scope).KeepAsync(detection, Cancel);
    }

    private async Task AssertKeptAsync(RecordingDetection made)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        RecordingDetection? kept = await Detections(scope).FindAsync(made.RecordingId, Cancel);

        Assert.NotNull(kept);
        Assert.Equal((made.RecordingId, made.ModelVersion, made.RulesVersion), (kept.RecordingId, kept.ModelVersion, kept.RulesVersion));
        Assert.Equal((made.State, made.CmShare, made.ProgrammeFrom), (kept.State, kept.CmShare, kept.ProgrammeFrom));
        Assert.Equal(
            (made.ExtractionVersionNumber, made.CatalogUntil, made.DetectedAt),
            (kept.ExtractionVersionNumber, kept.CatalogUntil, kept.DetectedAt));
        Assert.Equal(made.Segments, kept.Segments);
        Assert.Equal(made.Snaps, kept.Snaps);
    }

    private async Task<int> CountAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Context(scope).Set<RecordingDetection>().CountAsync(Cancel);
    }

    private async Task<SkippableRecordings> CountSkippableAsync(double threshold)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Detections(scope).CountSkippableAsync(threshold, Cancel);
    }

    private static CarinaDbContext Context(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<CarinaDbContext>();

    private static IRecordingDetectionRepository Detections(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingDetectionRepository>();

    private static ISegmentModelVersionRepository Versions(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ISegmentModelVersionRepository>();
}
