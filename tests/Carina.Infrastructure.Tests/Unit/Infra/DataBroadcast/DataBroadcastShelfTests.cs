using System.Text;

using Carina.Domain.Captions;
using Carina.Domain.DataBroadcast;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Captions;
using Carina.Infrastructure.DataBroadcast;
using Carina.Infrastructure.Tests.Fixtures;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.DataBroadcast;

[Trait("Category", "Unit")]
public sealed class DataBroadcastShelfTests : IDisposable
{
    private const int Entry = 0x40;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly string room = Directory.CreateTempSubdirectory("carina-data-broadcast-shelf-").FullName;

    private readonly WrittenLines lines = new();

    private string Shelved => Path.Combine(room, "captions");

    public void Dispose() => Directory.Delete(room, recursive: true);

    [Fact(DisplayName = "BR-BD-005: a record is kept beside the captions under the recording's id and read back")]
    public async Task ARecordIsKeptBesideTheCaptionsAndReadBack()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId id = RecordingId.New();

        await shelf.KeepAsync(id, Record("<bml>1</bml>"), Cancel);

        Assert.Equal(Path.Combine(Shelved, id.Wire + ".databroadcast"), shelf.PathOf(id));
        Assert.True(shelf.Holds(id));
        Assert.Equal("<bml>1</bml>", Body(await shelf.ReadAsync(id, Cancel)));
        Assert.Equal([id.Wire + ".databroadcast"], Directory.EnumerateFiles(Shelved).Select(Path.GetFileName));
    }

    [Fact(DisplayName = "BR-BD-005: a record kept again takes the place of the one before and leaves nothing unfinished")]
    public async Task ARecordKeptAgainTakesThePlaceOfTheOneBefore()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId id = RecordingId.New();

        await shelf.KeepAsync(id, Record("<bml>1</bml>"), Cancel);
        await shelf.KeepAsync(id, Record("<bml>2</bml>"), Cancel);

        Assert.Equal("<bml>2</bml>", Body(await shelf.ReadAsync(id, Cancel)));
        Assert.Single(Directory.EnumerateFiles(Shelved));
    }

    [Fact(DisplayName = "BR-BD-005: a record that cannot be written leaves the one kept before and nothing unfinished")]
    public async Task ARecordThatCannotBeWrittenLeavesTheOneKeptBefore()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId id = RecordingId.New();
        await shelf.KeepAsync(id, Record("<bml>1</bml>"), Cancel);

        await Assert.ThrowsAsync<ArgumentException>(() => shelf.KeepAsync(id, TooManyVersions(), Cancel));

        Assert.Equal("<bml>1</bml>", Body(await shelf.ReadAsync(id, Cancel)));
        Assert.Equal([id.Wire + ".databroadcast"], Directory.EnumerateFiles(Shelved).Select(Path.GetFileName));
    }

    [Fact(DisplayName = "BR-BD-005: a file on the shelf that is not a record reads as none, as does a record never kept")]
    public async Task AFileThatIsNotARecordReadsAsNone()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId spoilt = RecordingId.New();
        Directory.CreateDirectory(Shelved);
        await File.WriteAllBytesAsync(shelf.PathOf(spoilt)!, Encoding.ASCII.GetBytes("CARINACC"), Cancel);

        Assert.Null(await shelf.ReadAsync(spoilt, Cancel));
        Assert.Null(await shelf.ReadAsync(RecordingId.New(), Cancel));
    }

    [Fact(DisplayName = "a file on the shelf that is not a record is a warning that names the recording, and a record never kept says nothing")]
    public async Task AFileThatIsNotARecordIsAWarningAndARecordNeverKeptSaysNothing()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId spoilt = RecordingId.New();
        Directory.CreateDirectory(Shelved);
        await File.WriteAllBytesAsync(shelf.PathOf(spoilt)!, Encoding.ASCII.GetBytes("CARINACC"), Cancel);

        await shelf.ReadAsync(RecordingId.New(), Cancel);
        await shelf.OutlineAsync(RecordingId.New(), Cancel);
        await shelf.ModuleAsync(RecordingId.New(), new ModuleVersionKey(Entry, 1, 0, 1), Cancel);
        Assert.False(shelf.Holds(RecordingId.New()));

        Assert.Empty(lines.Everything);

        await shelf.ReadAsync(spoilt, Cancel);
        await shelf.OutlineAsync(spoilt, Cancel);

        Assert.Equal(2, lines.Everything.Count);
        Assert.All(
            lines.Everything,
            line => Assert.Equal((LogLevel.Warning, spoilt.Wire, true), (line.Level, line.Only("Recording"), line.Text.Contains("cannot be read as one", StringComparison.Ordinal))));
    }

    [Fact(DisplayName = "a record that holds a value the reading refuses is answered as not there, and the warning carries what the reading threw")]
    public async Task ARecordThatHoldsAValueTheReadingRefusesCarriesWhatWasThrown()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId id = RecordingId.New();
        await shelf.KeepAsync(id, Record("<bml>1</bml>"), Cancel);
        byte[] whole = await File.ReadAllBytesAsync(shelf.PathOf(id)!, Cancel);
        whole[DataBroadcastRecordFormat.HeaderLength + RecordedCarousel.HeaderBytes + 10] = 1;
        await File.WriteAllBytesAsync(shelf.PathOf(id)!, whole, Cancel);

        Assert.Null(await shelf.ReadAsync(id, Cancel));
        Assert.Null(await shelf.ModuleAsync(id, new ModuleVersionKey(Entry, 1, 0, 1), Cancel));

        Assert.Equal(2, lines.Everything.Count);
        Assert.All(
            lines.Everything,
            line => Assert.Equal((LogLevel.Warning, id.Wire, true), (line.Level, line.Only("Recording"), line.Thrown is ArgumentOutOfRangeException)));
        Assert.Contains("cannot be read as one", lines.Everything[0].Text, StringComparison.Ordinal);
        Assert.Contains("holds a value that cannot be read", lines.Everything[1].Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a record kept whose head cannot be read is a warning with what went wrong once, only Debug while it lasts, and a warning anew after it was read in between")]
    public async Task ARecordWhoseHeadCannotBeReadIsSaidOnceWhileItLasts()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId id = RecordingId.New();
        Directory.CreateDirectory(shelf.PathOf(id)!);

        Assert.False(shelf.Holds(id));
        Assert.False(shelf.Holds(id));

        WrittenLine told = Assert.Single(lines.At(LogLevel.Warning));
        Assert.IsType<UnauthorizedAccessException>(told.Thrown);
        Assert.Equal(id.Wire, told.Only("Recording"));
        Assert.Contains("could not be read", told.Text, StringComparison.Ordinal);
        WrittenLine again = Assert.Single(lines.At(LogLevel.Debug));
        Assert.IsType<UnauthorizedAccessException>(again.Thrown);

        Directory.Delete(shelf.PathOf(id)!);
        await shelf.KeepAsync(id, Record("<bml>1</bml>"), Cancel);
        Assert.True(shelf.Holds(id));
        File.Delete(shelf.PathOf(id)!);
        Directory.CreateDirectory(shelf.PathOf(id)!);
        Assert.False(shelf.Holds(id));

        Assert.Equal(2, lines.At(LogLevel.Warning).Count);
    }

    [Fact(DisplayName = "a record whose head could not be read and that is then gone is no longer remembered, so the same trouble under it later is a warning anew")]
    public void ARecordThatIsGoneIsNoLongerRemembered()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId id = RecordingId.New();
        Directory.CreateDirectory(shelf.PathOf(id)!);

        Assert.False(shelf.Holds(id));
        Directory.Delete(shelf.PathOf(id)!);
        Assert.False(shelf.Holds(id));
        Directory.CreateDirectory(shelf.PathOf(id)!);
        Assert.False(shelf.Holds(id));

        Assert.Equal(2, lines.At(LogLevel.Warning).Count);
        Assert.Empty(lines.At(LogLevel.Debug));
    }

    [Fact(DisplayName = "BR-BS-001: the shelf holds a record only under a recording it keeps one for, and a record forgotten is gone")]
    public async Task TheShelfHoldsOnlyTheRecordsItKeeps()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId kept = RecordingId.New();
        RecordingId forgotten = RecordingId.New();
        await shelf.KeepAsync(kept, Record("<bml>1</bml>"), Cancel);
        await shelf.KeepAsync(forgotten, Record("<bml>1</bml>"), Cancel);
        RecordingId captioned = RecordingId.New();
        RecordingId unfinished = RecordingId.New();
        RecordingId empty = RecordingId.New();
        await File.WriteAllBytesAsync(Path.Combine(Shelved, captioned.Wire + CaptionSettings.Extension), [0], Cancel);
        await File.WriteAllBytesAsync(Path.Combine(Shelved, unfinished.Wire + DataBroadcastShelf.Extension + CaptionShelf.Unfinished), [0], Cancel);
        await File.WriteAllBytesAsync(Path.Combine(Shelved, empty.Wire + DataBroadcastShelf.Extension), [], Cancel);

        shelf.Forget(forgotten);
        shelf.Forget(RecordingId.New());

        Assert.True(shelf.Holds(kept));
        Assert.False(shelf.Holds(forgotten));
        Assert.False(shelf.Holds(captioned));
        Assert.False(shelf.Holds(unfinished));
        Assert.False(shelf.Holds(empty));
    }

    [Fact(DisplayName = "BR-BS-001: an empty file, or one whose head is not a record's, under a recording's name is no record kept")]
    public async Task AnEmptyOrBrokenFileIsNoRecordKept()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId kept = RecordingId.New();
        RecordingId empty = RecordingId.New();
        RecordingId cut = RecordingId.New();
        RecordingId another = RecordingId.New();
        await shelf.KeepAsync(kept, Record("<bml>1</bml>"), Cancel);
        byte[] whole = await File.ReadAllBytesAsync(shelf.PathOf(kept)!, Cancel);
        await File.WriteAllBytesAsync(shelf.PathOf(empty)!, [], Cancel);
        await File.WriteAllBytesAsync(shelf.PathOf(cut)!, whole[..(DataBroadcastRecordFormat.HeaderLength - 1)], Cancel);
        await File.WriteAllBytesAsync(shelf.PathOf(another)!, [.. "CARINACC"u8, .. whole[8..]], Cancel);

        Assert.True(shelf.Holds(kept));
        Assert.False(shelf.Holds(empty));
        Assert.False(shelf.Holds(cut));
        Assert.False(shelf.Holds(another));
    }

    [Fact(DisplayName = "BR-BA-001: a version of a record kept for a recording is found on the shelf, and none is found for a recording with no record")]
    public async Task AVersionOfARecordKeptIsFoundOnTheShelf()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId id = RecordingId.New();
        await shelf.KeepAsync(id, Record("<bml>1</bml>"), Cancel);

        ModuleVersion? found = await shelf.ModuleAsync(id, new ModuleVersionKey(Entry, 1, 0, 1), Cancel);

        Assert.Equal("<bml>1</bml>", Encoding.UTF8.GetString(Assert.Single(found!.Resources).Body.Span));
        Assert.Null(await shelf.ModuleAsync(id, new ModuleVersionKey(Entry, 1, 0, 2), Cancel));
        Assert.Null(await shelf.ModuleAsync(RecordingId.New(), new ModuleVersionKey(Entry, 1, 0, 1), Cancel));
        Assert.Null(await new DataBroadcastShelf(new CaptionSettings(), NullLogger<DataBroadcastShelf>.Instance).ModuleAsync(id, new ModuleVersionKey(Entry, 1, 0, 1), Cancel));
    }

    [Fact(DisplayName = "BR-BA-001: the outline of a record kept for a recording is read from the shelf, and none for a recording with no record")]
    public async Task TheOutlineOfARecordKeptIsReadFromTheShelf()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId id = RecordingId.New();
        await shelf.KeepAsync(id, Record("<bml>1</bml>"), Cancel);

        DataBroadcastOutline? outline = await shelf.OutlineAsync(id, Cancel);

        Assert.Equal((Entry, 1u), (outline!.EntryTag, Assert.Single(outline.Carousels).DownloadId));
        Assert.Null(await shelf.OutlineAsync(RecordingId.New(), Cancel));
        Assert.Null(await new DataBroadcastShelf(new CaptionSettings(), NullLogger<DataBroadcastShelf>.Instance).OutlineAsync(id, Cancel));
    }

    [Fact(DisplayName = "BR-BA-001: the shelf tells the bytes the record kept for a recording takes, and nothing for one with none")]
    public async Task TheShelfTellsTheBytesARecordTakes()
    {
        DataBroadcastShelf shelf = Shelf();
        RecordingId id = RecordingId.New();
        DataBroadcastRecord record = Record("<bml>1</bml>");
        await shelf.KeepAsync(id, record, Cancel);

        Assert.Equal(record.Bytes, shelf.BytesOf(id));
        Assert.Null(shelf.BytesOf(RecordingId.New()));
        Assert.Null(new DataBroadcastShelf(new CaptionSettings(), NullLogger<DataBroadcastShelf>.Instance).BytesOf(id));
    }

    [Fact]
    public void AShelfWithNowhereToKeepRecordsKeepsNothing()
    {
        DataBroadcastShelf shelf = new(new CaptionSettings(), NullLogger<DataBroadcastShelf>.Instance);

        Assert.False(shelf.KeepsAnything);
        Assert.Null(shelf.PathOf(RecordingId.New()));
        Assert.False(shelf.Holds(RecordingId.New()));
    }

    private DataBroadcastShelf Shelf() => new(new CaptionSettings { WrittenTo = Shelved }, lines.For<DataBroadcastShelf>());

    private static DataBroadcastRecord Record(string startup)
        => new(
            0,
            Entry,
            [new RecordedCarousel(Entry, 1, [new ModuleVersion(Entry, 0, 1, 0, 0, [new CarouselResource("startup.bml", "text/X-arib-bml", ResourceForm.Text, Encoding.UTF8.GetBytes(startup))])])],
            [],
            false);

    private static DataBroadcastRecord TooManyVersions()
        => new(
            0,
            Entry,
            [
                new RecordedCarousel(
                    Entry,
                    1,
                    [
                        .. Enumerable.Range(0, ushort.MaxValue + 1)
                            .Select(each => new ModuleVersion(Entry, each / 256, each % 256, 0, 0, [new CarouselResource("a", "image/jpeg", ResourceForm.Binary, new byte[] { 1 })])),
                    ]),
            ],
            [],
            false);

    private static string Body(DataBroadcastRecord? record)
        => Encoding.UTF8.GetString(record!.Carousels[0].Versions[0].Resources[0].Body.Span);
}
