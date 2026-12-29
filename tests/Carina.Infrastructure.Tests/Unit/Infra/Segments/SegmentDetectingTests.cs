using System.Text;

using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using static Carina.Infrastructure.Tests.Unit.Infra.Segments.SegmentDetectionHarness;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentDetectingTests
{
    private static readonly uint[] Fifteen = [.. Enumerable.Range(1, 938).Select(frame => (uint)frame * 2_654_435_761u)];

    [Fact(DisplayName = "a detection reads the recording's readings as far as its data was read, with the gaps the reading found")]
    public async Task ADetectionReadsTheRecordingsReadings()
    {
        using SegmentDetectionHarness harness = new();
        LearningDataGap gap = new(TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(101));
        RecordingId recording = await harness.ReadAsync(0, "架空の物語", cuts: [100], gap: gap);

        DetectionInputs inputs = await GatherAsync(harness, recording);

        Assert.Equal(TimeSpan.FromSeconds(Seconds), inputs.Evidence.Length);
        Assert.Equal(Seconds * FramesASecond, inputs.Evidence.Frames.Length);
        Assert.Contains(SoundLoudness.Silent, inputs.Evidence.Loudness.ToArray());
        Assert.Equal([gap], inputs.Evidence.Gaps);
        Assert.Equal(TimeSpan.Zero, inputs.Context.ProgrammeStarts);
    }

    [Fact(DisplayName = "BR-CD-034: a detection knows the name of the programme that follows on the same service, and the letters common in the guide")]
    public async Task ADetectionKnowsTheNameOfTheNextProgramme()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(0, "架空の物語");
        ProgrammeCopy copy = harness.Records.Row(recording)!.Programme;
        DateTime ends = copy.ProgrammeEndsAt!.Value;
        harness.Guide.Programmes.AddRange([Following(7, "次の番組", ends), Following(8, "昼の番組", ends.AddDays(1)), Following(9, "夜の番組", ends.AddDays(2))]);

        DetectionInputs inputs = await GatherAsync(harness, recording);

        Assert.Equal((copy.Name, "次の番組"), (inputs.Context.ProgrammeName, inputs.Context.NextProgrammeName));
        Assert.True(inputs.Context.CommonPairs.Has((new Rune('番'), new Rune('組'))));

        Programme Following(int carried, string name, DateTime starts) => Programme.Rehydrate(
            new ProgrammeId(copy.NetworkId, copy.ServiceId, new EventId(carried)), new TransportStreamId(50_001), starts, starts.AddMinutes(30), name, string.Empty, isShadow: false, Now);
    }

    [Fact(DisplayName = "a detection reads the fingerprints of the sound, the differences between the channels, the outlines in the corners, the captions and the lines of the captions of a recording too, where they are kept")]
    public async Task ADetectionReadsTheRestOfTheReadings()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(0, "架空の物語");
        ChannelDifference[] channels = [new(80, 30), new(20, 40)];
        byte[] outlines = [.. Enumerable.Range(0, CornerOutline.Bytes).Select(at => (byte)(at % 2))];
        byte[] captions = [CaptionPresence.Hidden, CaptionPresence.Shown];
        CaptionLineStart[] lines = [new(TimeSpan.FromSeconds(1.5), CaptionLineKind.SongMark)];
        LearningDataChunk chunk = LearningDataChunk.Of(0, FrameClock.Of(FramesASecond, 1, TimeSpan.Zero), Fifteen, [], channels, [], outlines);
        LearningDataPart[] parts =
        [
            LearningDataPart.Of(chunk, LearningDataKind.SoundFingerprints),
            LearningDataPart.Of(chunk, LearningDataKind.ChannelDifferences),
            LearningDataPart.Of(chunk, LearningDataKind.CornerOutlines),
            LearningDataPart.OfCaptions(0, captions),
            LearningDataPart.OfCaptionLines(0, lines),
        ];

        foreach (LearningDataPart part in parts)
        {
            await harness.Data.KeepAsync(LearningDataBlock.Of(recording, part, ExtractionVersion.Current, Now), CancellationToken.None);
        }

        SegmentEvidence evidence = (await GatherAsync(harness, recording)).Evidence;

        Assert.Equal(Fifteen, evidence.Fingerprints.ToArray());
        Assert.Equal(channels, evidence.Channels.ToArray());
        Assert.Equal(outlines, evidence.Outlines.ToArray());
        Assert.Equal(captions, evidence.Captions.ToArray());
        Assert.Equal(lines, evidence.CaptionLines.ToArray());
    }

    [Fact(DisplayName = "BR-CD-038: the caption lines kept for a recording change nothing in what its detection answers")]
    public async Task TheCaptionLinesChangeNothingInTheDetection()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(0, "架空の物語", cuts: AnOpening, anime: true);
        SegmentModelVersion learned = harness.Versions.Keep(2, HandMadeModels.ForBothThemes);
        CaptionLineStart[] lines = [new(TimeSpan.FromSeconds(60), CaptionLineKind.SongMark), new(TimeSpan.FromSeconds(130), CaptionLineKind.Words)];

        RecordingDetection without = await DetectAsync(harness, recording, learned);
        await harness.Data.KeepAsync(LearningDataBlock.Of(recording, LearningDataPart.OfCaptionLines(0, lines), ExtractionVersion.Current, Now), CancellationToken.None);
        RecordingDetection with = await DetectAsync(harness, recording, learned);

        Assert.Equal(SegmentDetectionState.Marked, without.State);
        Assert.Equal((without.State, without.RulesVersion), (with.State, with.RulesVersion));
        Assert.Equal(without.Segments, with.Segments);
    }

    [Fact(DisplayName = "the catalog's stretches heard in the recording are read with their entry's kind, or the kind the stretch alone is taken for")]
    public async Task TheCatalogsStretchesAreReadWithTheirKinds()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(0, "架空の物語");
        RecordingId elsewhere = await harness.ReadAsync(3, "架空のクイズ");
        ProgrammeCopy programme = harness.Records.Row(recording)!.Programme;
        CatalogEntryId id = CatalogEntryId.New();
        CatalogOccurrence[] heard =
        [
            CatalogOccurrence.Found(id, recording, new SoundSpan(TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(115)), programme, 0.05, Now),
            CatalogOccurrence.Found(id, recording, new SoundSpan(TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(215)), programme, 0.05, Now),
            CatalogOccurrence.Found(id, elsewhere, new SoundSpan(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(65)), harness.Records.Row(elsewhere)!.Programme, 0.05, Now),
        ];
        harness.Catalog.Entries.Add(CatalogEntry.Start(id, Fifteen, [.. heard.Select(occurrence => PlacedOccurrence.Of(occurrence, null))], SeriesLinks.None, Now));
        harness.Catalog.Occurrences.AddRange([heard[0], Overridden(heard[1], SegmentKind.Programme), heard[2]]);

        DetectionInputs inputs = await GatherAsync(harness, recording);

        Assert.Equal(CatalogKind.Cm, harness.Catalog.Entries[0].Kind);
        Assert.Equal(
            [(100d, SegmentKind.Break), (200d, SegmentKind.Programme)],
            inputs.Context.Catalog.Select(stretch => (stretch.Starts.TotalSeconds, stretch.Kind!.Value)));
    }

    [Fact(DisplayName = "BR-CS-003, BR-CD-029: a detection carries the number of the version it was made with, and that version's model shows an opening the rules leave undecided, which a version without a model does not")]
    public async Task TheModelOfTheVersionReachesTheDetection()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(0, "架空の物語", cuts: AnOpening, anime: true);
        SegmentModelVersion rulesAlone = harness.Versions.InUse;
        SegmentModelVersion learned = harness.Versions.Keep(2, HandMadeModels.ForBothThemes);

        RecordingDetection byTheRules = await DetectAsync(harness, recording, rulesAlone);
        RecordingDetection byTheModel = await DetectAsync(harness, recording, learned);

        Assert.Equal((rulesAlone.Number, SegmentDetectionState.NothingFound), (byTheRules.ModelVersion, byTheRules.State));
        Assert.Equal((learned.Number, SegmentDetectionState.Marked), (byTheModel.ModelVersion, byTheModel.State));
        Assert.Equal(
            [(0d, 60d, SegmentKind.Programme, null), (60d, 130d, SegmentKind.Opening, 0.881), (130d, 300d, SegmentKind.Programme, null)],
            byTheModel.Segments.Select(segment => (Math.Round(segment.Starts.TotalSeconds, 1), Math.Round(segment.Ends.TotalSeconds, 1), segment.Kind, Chance(segment))));
        Assert.Equal((Now, Now, LearningData.ExtractionVersion), (byTheModel.CatalogUntil, byTheModel.DetectedAt, byTheModel.ExtractionVersionNumber));
    }

    [Fact(DisplayName = "BR-CD-029: the model of the version has no say in a recording that is not an anime")]
    public async Task TheModelHasNoSayInARecordingThatIsNotAnAnime()
    {
        using SegmentDetectionHarness harness = new();
        RecordingId recording = await harness.ReadAsync(0, "架空の物語", cuts: AnOpening);

        RecordingDetection detection = await DetectAsync(harness, recording, harness.Versions.Keep(2, HandMadeModels.ForBothThemes));

        Assert.Equal((2, SegmentDetectionState.NothingFound), (detection.ModelVersion, detection.State));
    }

    private static async Task<DetectionInputs> GatherAsync(SegmentDetectionHarness harness, RecordingId recording)
        => await harness.Detecting().GatherAsync(harness.Records.Row(recording)!, CancellationToken.None);

    private static async Task<RecordingDetection> DetectAsync(SegmentDetectionHarness harness, RecordingId recording, SegmentModelVersion version)
    {
        SegmentDetecting detecting = harness.Detecting();
        LearningExtraction record = harness.Records.Row(recording)!;

        return await detecting.DetectAsync(record, await detecting.PartsAsync(record, CancellationToken.None), version, Now, CancellationToken.None);
    }

    private static double? Chance(SegmentSpan segment) => segment.Probability is double chance ? Math.Round(chance, 3) : null;

    private static CatalogOccurrence Overridden(CatalogOccurrence found, SegmentKind kind)
        => CatalogOccurrence.Rehydrate(
            1,
            found.EntryId,
            found.RecordingId,
            found.StartsAt,
            found.EndsAt,
            found.NetworkId,
            found.ServiceId,
            found.SeriesName,
            found.RecordingStartedAt,
            found.BitErrorRate,
            kind,
            found.MatchedAt);
}
