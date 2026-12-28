using Carina.Domain.Captions;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class CaptionLineStartsTests
{
    private const string Song = "♬〜";

    private const string Said = "架空の台詞";

    private static readonly TimeSpan Begins = TimeSpan.FromSeconds(4100.25);

    [Fact(DisplayName = "BR-CD-038: every caption line is kept as when it starts on the recording's own time, to the millisecond, and which kind it is")]
    public void EveryLineIsKeptAsWhenItStartsAndItsKind()
    {
        CaptionRecord record = Record(Line(4103.7506, Said), Line(4105.5, null), Line(4108.25, Song), Line(4109, "♬「架空の歌」"), Line(4110, "♬〜（拍手）"));

        LearningDataPart part = Assert.Single(CaptionLineStarts.Parts(record, TimeSpan.FromSeconds(10)));

        Assert.Equal((LearningDataKind.CaptionLines, 0, 5), (part.Kind, part.Index, part.Count));
        Assert.Equal(
            [
                At(3500, CaptionLineKind.Words),
                At(5250, CaptionLineKind.Nothing),
                At(8000, CaptionLineKind.SongMark),
                At(8750, CaptionLineKind.Lyrics),
                At(9750, CaptionLineKind.SongMarkAndWords),
            ],
            part.CaptionLines.ToArray());
    }

    [Fact(DisplayName = "BR-CD-038: a line that starts as another of its kind is on screen is kept as a line of its own")]
    public void ALineAfterAnotherOfItsKindIsKept()
    {
        CaptionRecord record = Record(Line(4101.25, "♬「架空の歌」"), Line(4103.25, "♬「二段目」"));

        Assert.Equal([At(1000, CaptionLineKind.Lyrics), At(3000, CaptionLineKind.Lyrics)], Only(record, 10));
    }

    [Fact(DisplayName = "BR-CD-038: of the lines before the recording's head only the one still on screen there is kept, at the head")]
    public void OfTheLinesBeforeTheHeadTheLastIsKeptAtTheHead()
    {
        CaptionRecord record = Record(Line(4090, Said), Line(4099, Song), Line(4102.25, null));

        Assert.Equal([At(0, CaptionLineKind.SongMark), At(2000, CaptionLineKind.Nothing)], Only(record, 10));
    }

    [Fact(DisplayName = "BR-CD-038: a line on a clock that began just before it came around is placed on the recording's own time")]
    public void ALineOnAClockThatCameAroundIsPlaced()
    {
        CaptionRecord record = new(1440, 1080, TimeSpan.FromSeconds(-2.5), [], [Line(1, Song)]);

        Assert.Equal([At(3500, CaptionLineKind.SongMark)], Only(record, 10));
    }

    [Fact(DisplayName = "BR-CD-038: a line that starts at the recording's end or past it is left out, and one just before it is kept")]
    public void ALineAtTheEndIsLeftOut()
    {
        CaptionRecord record = Record(Line(4104.75, Song), Line(4105, Said), Line(4106, null));

        Assert.Equal([At(4500, CaptionLineKind.SongMark)], Only(record, 4.75));
    }

    [Fact(DisplayName = "BR-CD-038: of the lines that start in the same millisecond the last is kept")]
    public void OfTheLinesInTheSameMillisecondTheLastIsKept()
    {
        CaptionRecord record = Record(Line(4101.2501, Said), Line(4101.2502, Song));

        Assert.Equal([At(1000, CaptionLineKind.SongMark)], Only(record, 10));
    }

    [Fact(DisplayName = "BR-CD-038: the lines are cut into the chunks of the learning data by where they start, and a chunk another line is still on screen in has none of its own")]
    public void TheLinesAreCutIntoChunksByWhereTheyStart()
    {
        double head = Begins.TotalSeconds;
        CaptionRecord record = Record(Line(head + 599.999, Song), Line(head + 1800, Said));

        IReadOnlyList<LearningDataPart> parts = CaptionLineStarts.Parts(record, TimeSpan.FromSeconds(1800.5));

        Assert.Equal([0, 1, 2, 3], parts.Select(part => part.Index));
        Assert.Equal([1, 0, 0, 1], parts.Select(part => part.Count));
        Assert.Equal([At(599_999, CaptionLineKind.SongMark)], parts[0].CaptionLines.ToArray());
        Assert.Equal([At(1_800_000, CaptionLineKind.Words)], parts[3].CaptionLines.ToArray());
    }

    [Fact(DisplayName = "BR-CD-038: a record without lines, and one of the old version that kept no text, give every chunk with nothing in it")]
    public void ARecordWithoutLinesGivesEmptyChunks()
    {
        CaptionRecord textless = new(1440, 1080, Begins, [new CaptionCue(4101 * CaptionCue.Hertz, new CaptionPlacement(0, 900, 100, 40, new byte[] { 0x89, 1 }))]);

        Assert.Null(textless.Lines);
        Assert.Equal([(0, 0), (1, 0)], CaptionLineStarts.Parts(Record(), TimeSpan.FromSeconds(700)).Select(part => (part.Index, part.Count)));
        Assert.Equal([(0, 0), (1, 0)], CaptionLineStarts.Parts(textless, TimeSpan.FromSeconds(700)).Select(part => (part.Index, part.Count)));
    }

    [Fact(DisplayName = "BR-CD-038: there is a chunk of lines for every chunk of whether captions are shown, and nothing read gives nothing")]
    public void ThereIsAChunkForEveryChunkOfWhetherCaptionsAreShown()
    {
        CaptionRecord record = Record(Line(4101, Song));

        Assert.All(
            new[] { 0, 0.5, 599.5, 600, 600.001, 1200, 4000 }.Select(TimeSpan.FromSeconds),
            length => Assert.Equal(CaptionPresence.Parts(record, length).Select(part => part.Index), CaptionLineStarts.Parts(record, length).Select(part => part.Index)));
        Assert.Empty(CaptionLineStarts.Parts(record, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptionLineStarts.Parts(record, TimeSpan.FromSeconds(-1)));
    }

    [Fact(DisplayName = "BR-CD-038: a part of caption lines holds whole milliseconds of its own chunk, one after another, each of a kind there is")]
    public void APartHoldsTheLinesOfItsOwnChunkInOrder()
    {
        CaptionLineStart line = At(600_000, CaptionLineKind.SongMark);

        Assert.Equal([line, At(1_199_999, CaptionLineKind.Nothing)], LearningDataPart.OfCaptionLines(1, [line, At(1_199_999, CaptionLineKind.Nothing)]).CaptionLines.ToArray());
        Assert.Throws<ArgumentException>(() => LearningDataPart.OfCaptionLines(-1, []));
        Assert.Throws<ArgumentException>(() => LearningDataPart.OfCaptionLines(0, [line]));
        Assert.Throws<ArgumentException>(() => LearningDataPart.OfCaptionLines(2, [line]));
        Assert.Throws<ArgumentException>(() => LearningDataPart.OfCaptionLines(1, [line, line]));
        Assert.Throws<ArgumentException>(() => LearningDataPart.OfCaptionLines(1, [At(600_002, CaptionLineKind.Words), At(600_001, CaptionLineKind.Words)]));
        Assert.Throws<ArgumentException>(() => LearningDataPart.OfCaptionLines(1, [line with { At = line.At + TimeSpan.FromTicks(1) }]));
        Assert.Throws<ArgumentException>(() => LearningDataPart.OfCaptionLines(1, [line with { Kind = default }]));
        Assert.Throws<ArgumentException>(() => LearningDataPart.OfCaptionLines(1, [line with { Kind = (CaptionLineKind)6 }]));
    }

    private static CaptionLineStart[] Only(CaptionRecord record, double seconds)
        => Assert.Single(CaptionLineStarts.Parts(record, TimeSpan.FromSeconds(seconds))).CaptionLines.ToArray();

    private static CaptionLineStart At(int milliseconds, CaptionLineKind kind) => new(TimeSpan.FromMilliseconds(milliseconds), kind);

    private static CaptionRecord Record(params CaptionLine[] lines) => new(1440, 1080, Begins, [], lines);

    private static CaptionLine Line(double seconds, string? text) => new((long)Math.Round(seconds * CaptionCue.Hertz), text);
}
