using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentEvidenceTests
{
    [Fact(DisplayName = "the readings of the parts are placed at their chunks' own time, a missing chunk heard as silence and unmeasured channels, and corners missing a chunk are not read at all")]
    public void ThePartsArePlacedAtTheirChunksTime()
    {
        LearningDataChunk first = Chunk(0, 600, loudness: 40, correlation: 190);
        LearningDataChunk third = Chunk(2, 10, loudness: 60, correlation: 120);
        LearningDataKind[] kinds = [LearningDataKind.Loudness, LearningDataKind.SoundFingerprints, LearningDataKind.ChannelDifferences, LearningDataKind.FrameLights, LearningDataKind.CornerOutlines];
        LearningDataPart[] parts = [.. new[] { third, first }.SelectMany(chunk => kinds.Select(kind => LearningDataPart.Of(chunk, kind)))];

        SegmentEvidence evidence = SegmentEvidence.Of(parts, TimeSpan.FromSeconds(1210), []);

        Assert.Equal((2 * SoundLoudness.PerChunk) + 500, evidence.Loudness.Length);
        Assert.Equal(40, evidence.Loudness[0]);
        Assert.Equal(SoundLoudness.Silent, evidence.Loudness[SoundLoudness.PerChunk]);
        Assert.Equal(60, evidence.Loudness[2 * SoundLoudness.PerChunk]);
        Assert.Equal((2 * SoundFingerprint.PerChunk) + 625, evidence.Fingerprints.Length);
        Assert.Equal((40u, 0u, 60u), (evidence.Fingerprints[0], evidence.Fingerprints[SoundFingerprint.PerChunk], evidence.Fingerprints[2 * SoundFingerprint.PerChunk]));
        Assert.Equal(ChannelDifference.Unmeasured, evidence.Channels[ChannelDifference.PerChunk].Correlation);
        Assert.Equal(120, evidence.Channels[2 * ChannelDifference.PerChunk].Correlation);
        Assert.Equal(6100, evidence.Frames.Length);
        Assert.Equal(TimeSpan.FromSeconds(1200), evidence.Frames[6000].At);
        Assert.Equal(TimeSpan.FromSeconds(599.9), evidence.Frames[5999].At);
        Assert.Equal(0, evidence.Outlines.Length);
        Assert.Equal(0, evidence.Captions.Length);
    }

    [Fact(DisplayName = "corners read through to a chunk are placed at their seconds")]
    public void CornersAreReadThroughToAChunk()
    {
        LearningDataPart[] parts = [.. new[] { Chunk(1, 10, 40, 190), Chunk(0, 600, 40, 190) }.Select(chunk => LearningDataPart.Of(chunk, LearningDataKind.CornerOutlines))];

        Assert.Equal(610 * CornerOutline.Bytes, SegmentEvidence.Of(parts, TimeSpan.FromSeconds(610), []).Outlines.Length);
        Assert.Equal(0, SegmentEvidence.Of(parts[..1], TimeSpan.FromSeconds(610), []).Outlines.Length);
    }

    [Fact(DisplayName = "the gaps the reading found are held with the readings")]
    public void TheGapsAreHeld()
    {
        LearningDataGap gap = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4));

        Assert.Equal([gap], SegmentEvidence.Of([LearningDataPart.Of(Chunk(0, 10, 40, 190), LearningDataKind.Loudness)], TimeSpan.FromSeconds(10), [gap]).Gaps);
    }

    [Fact(DisplayName = "captions are read when a part holds them, and a chunk missing from them shows none")]
    public void CaptionsAreReadWhenAPartHoldsThem()
    {
        byte[] shown = [.. Enumerable.Repeat(CaptionPresence.Shown, 600)];

        SegmentEvidence evidence = SegmentEvidence.Of([LearningDataPart.OfCaptions(1, shown)], TimeSpan.FromSeconds(1200), []);

        Assert.Equal(1200, evidence.Captions.Length);
        Assert.Equal(CaptionPresence.Hidden, evidence.Captions[0]);
        Assert.Equal(CaptionPresence.Shown, evidence.Captions[600]);
    }

    [Fact(DisplayName = "BR-CD-038: the caption lines of the parts follow one another across the chunks, as far as the recording was read")]
    public void TheCaptionLinesFollowOneAnother()
    {
        CaptionLineStart[] lines = [Line(10, CaptionLineKind.SongMark), Line(1210, CaptionLineKind.Nothing), Line(1220, CaptionLineKind.Words)];
        LearningDataPart[] parts = [LearningDataPart.OfCaptionLines(2, lines[1..]), LearningDataPart.OfCaptionLines(0, lines[..1]), LearningDataPart.OfCaptionLines(1, [])];

        Assert.Equal(lines, SegmentEvidence.Of(parts, TimeSpan.FromSeconds(1230), []).CaptionLines.ToArray());
        Assert.Equal(lines[..2], SegmentEvidence.Of(parts, TimeSpan.FromSeconds(1220), []).CaptionLines.ToArray());
    }

    [Fact(DisplayName = "BR-CD-038: caption lines missing a chunk are not read at all, as nothing says how long the line before it stayed on screen")]
    public void CaptionLinesMissingAChunkAreNotRead()
    {
        LearningDataPart[] parts = [LearningDataPart.OfCaptionLines(0, [Line(10, CaptionLineKind.SongMark)]), LearningDataPart.OfCaptionLines(2, [Line(1210, CaptionLineKind.Nothing)])];

        Assert.Equal(0, SegmentEvidence.Of(parts, TimeSpan.FromSeconds(1230), []).CaptionLines.Length);
        Assert.Equal(0, SegmentEvidence.Of([], TimeSpan.FromSeconds(1230), []).CaptionLines.Length);
    }

    [Theory(DisplayName = "BR-CD-038: caption lines that do not reach the end of the recording are not read at all")]
    [InlineData(1200, 1)]
    [InlineData(1200.1, 0)]
    public void CaptionLinesReachTheEnd(double length, int read)
    {
        LearningDataPart[] parts = [LearningDataPart.OfCaptionLines(0, [Line(10, CaptionLineKind.SongMark)]), LearningDataPart.OfCaptionLines(1, [])];

        Assert.Equal(read, SegmentEvidence.Of(parts, TimeSpan.FromSeconds(length), []).CaptionLines.Length);
    }

    [Fact(DisplayName = "readings of no length, frames out of order, broken corners, captions that are neither shown nor hidden and caption lines out of order are refused")]
    public void BrokenReadingsAreRefused()
    {
        PlacedFrame frame = new(TimeSpan.FromSeconds(1), new FrameLight(0, 0));

        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentEvidence.Of(TimeSpan.Zero, [], [], [], [], [], [], []));
        Assert.Throws<ArgumentException>(() => SegmentEvidence.Of(TimeSpan.FromSeconds(10), [], [], [], [frame, frame], [], [], []));
        Assert.Throws<ArgumentException>(() => SegmentEvidence.Of(TimeSpan.FromSeconds(10), [], [], [], [], new byte[3], [], []));
        Assert.Throws<ArgumentException>(() => SegmentEvidence.Of(TimeSpan.FromSeconds(10), [], [], [], [], [], [2], []));
        Assert.Throws<ArgumentException>(() => SegmentEvidence.Of(TimeSpan.FromSeconds(10), [], [], [], [], [], [], [], [Line(1, CaptionLineKind.Words), Line(1, CaptionLineKind.Nothing)]));
    }

    private static CaptionLineStart Line(double seconds, CaptionLineKind kind) => new(TimeSpan.FromSeconds(seconds), kind);

    private static LearningDataChunk Chunk(int index, int seconds, byte loudness, byte correlation)
    {
        FrameClock clock = FrameClock.Of(10, 1, LearningData.ChunkStarts(index));

        return LearningDataChunk.Of(
            index,
            clock,
            [.. Enumerable.Repeat((uint)loudness, seconds * SoundReader.SampleRate / SoundFingerprint.Hop)],
            [.. Enumerable.Repeat(loudness, seconds * SoundReader.SampleRate / SoundLoudness.Hop)],
            [.. Enumerable.Repeat(new ChannelDifference(correlation, 100), seconds * SoundReader.SampleRate / ChannelDifference.Hop)],
            [.. Enumerable.Repeat(new FrameLight(128, 2), seconds * 10)],
            new byte[seconds * CornerOutline.Bytes]);
    }
}
