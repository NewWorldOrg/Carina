using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class SpeechModelFolderTests : IDisposable
{
    private static readonly SpeechModel Model = MadeUpSpeechModels.Of("first", parts: ["encoder", "decoder"]);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly TempTree tree = new();

    private readonly KeptLines<SpeechModelFolder> log = new();

    private readonly HandTurnedClock clock = new();

    private readonly SpeechModelFolder folder;

    public SpeechModelFolderTests() => folder = At(tree.Root);

    public void Dispose() => tree.Dispose();

    [Fact(DisplayName = "BR-CD-039: a model is missing until every file of it is there, unchecked until each was read, and checked once each holds what was published")]
    public async Task AModelIsCheckedOnceEachFileIs()
    {
        Assert.Equal(SpeechModelFiles.Missing, folder.StandingOf(Model));

        Hold("first-encoder.bin");
        await folder.CheckAsync(Model, Cancel);
        Assert.Equal(SpeechModelFiles.Missing, folder.StandingOf(Model));
        Assert.Equal(SpeechModelFiles.Checked, folder.StandingOf(Model.Files[0]));

        Hold("first-decoder.bin");
        Assert.Equal(SpeechModelFiles.Unchecked, folder.StandingOf(Model));

        await folder.CheckAsync(Model, Cancel);
        Assert.Equal(SpeechModelFiles.Checked, folder.StandingOf(Model));
        Assert.Empty(log.Lines);
    }

    [Theory(DisplayName = "BR-CD-039: a file of another length, or of the same length holding something else, is deleted, and the other file stays")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWrongFileIsDeleted(bool sameLength)
    {
        Hold("first-encoder.bin");
        HoldWrong("first-decoder.bin", sameLength, TimeSpan.FromHours(1));

        await folder.CheckAsync(Model, Cancel);

        Assert.Equal(["first-encoder.bin"], Files());
        Assert.Equal(SpeechModelFiles.Missing, folder.StandingOf(Model));
        Assert.Contains("first-decoder.bin", Assert.Single(log.Lines, line => line.Level is LogLevel.Warning).Line, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "BR-CD-039: a file replaced after it was checked is checked again, and one of another length or taken away is missing at once")]
    public async Task AFileReplacedIsCheckedAgain()
    {
        Hold("first-encoder.bin");
        Hold("first-decoder.bin");
        await folder.CheckAsync(Model, Cancel);

        HoldWrong("first-decoder.bin", sameLength: true, TimeSpan.Zero);
        Assert.Equal(SpeechModelFiles.Unchecked, folder.StandingOf(Model));

        HoldWrong("first-decoder.bin", sameLength: false, TimeSpan.Zero);
        Assert.Equal(SpeechModelFiles.Missing, folder.StandingOf(Model));

        Hold("first-decoder.bin", TimeSpan.Zero);
        Assert.Equal(SpeechModelFiles.Unchecked, folder.StandingOf(Model));

        File.Delete(tree.Under("first-decoder.bin"));
        Assert.Equal(SpeechModelFiles.Missing, folder.StandingOf(Model));
    }

    [Theory(DisplayName = "BR-CD-039: a file still being copied into the folder counts as missing and is left alone without a word, and is checked once the whole of it is there")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFileStillBeingCopiedIsLeftAlone(bool lengthSetFirst)
    {
        Hold("first-encoder.bin");

        for (int look = 0; look < 5; look++)
        {
            HoldWrong("first-decoder.bin", lengthSetFirst, TimeSpan.FromSeconds(1));
            await folder.CheckAsync(Model, Cancel);
            Assert.Equal(SpeechModelFiles.Missing, folder.StandingOf(Model));
            clock.Turn(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(["first-decoder.bin", "first-encoder.bin"], Files());

        Hold("first-decoder.bin", TimeSpan.Zero);
        await folder.CheckAsync(Model, Cancel);

        Assert.Equal(SpeechModelFiles.Checked, folder.StandingOf(Model));
        Assert.Empty(log.Lines);
    }

    [Theory(DisplayName = "BR-CD-039: a wrong file is deleted once nothing was written to it for two minutes, and not before")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWrongFileIsDeletedOnceNothingWasWrittenForTwoMinutes(bool sameLength)
    {
        HoldWrong("first-decoder.bin", sameLength, TimeSpan.Zero);
        await folder.CheckAsync(Model, Cancel);

        clock.Turn(TimeSpan.FromSeconds(119));
        await folder.CheckAsync(Model, Cancel);
        Assert.Equal(["first-decoder.bin"], Files());

        clock.Turn(TimeSpan.FromSeconds(1));
        await folder.CheckAsync(Model, Cancel);
        Assert.Empty(Files());
        Assert.Single(log.Lines);
    }

    [Fact(DisplayName = "BR-CD-039: a wrong file another is written over while it is being checked is left alone")]
    public async Task AFileWrittenOverDuringTheCheckIsLeftAlone()
    {
        HoldWrong("first-decoder.bin", sameLength: true, TimeSpan.FromHours(1));
        SpeechModelFolder checking = At(tree.Root, new ClockThatIsAsked(clock, () => HoldWrong("first-decoder.bin", sameLength: false, TimeSpan.Zero)));

        await checking.CheckAsync(Model, Cancel);

        Assert.Equal(["first-decoder.bin"], Files());
        Assert.Empty(log.Lines);
    }

    [Fact(DisplayName = "BR-CD-039: a file that cannot be read counts as missing, is told of once and kept, and is checked once it can be read though nothing was written to it")]
    public async Task AFileThatCannotBeReadIsKept()
    {
        Hold("first-encoder.bin");
        Hold("first-decoder.bin");

        using (new FileStream(tree.Under("first-decoder.bin"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await folder.CheckAsync(Model, Cancel);
            await folder.CheckAsync(Model, Cancel);
            Assert.Equal(SpeechModelFiles.Missing, folder.StandingOf(Model));
        }

        Assert.Equal(["first-decoder.bin", "first-encoder.bin"], Files());
        (LogLevel level, string line, Exception? failure) = Assert.Single(log.Lines);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains("first-decoder.bin", line, StringComparison.Ordinal);
        Assert.IsType<IOException>(failure);

        await folder.CheckAsync(Model, Cancel);
        Assert.Equal(SpeechModelFiles.Checked, folder.StandingOf(Model));
    }

    [Fact(DisplayName = "BR-CD-039: a file that was there when it was looked for and is gone when it is opened counts as missing without a word")]
    public async Task AFileGoneWhenItIsOpenedIsNotToldOf()
    {
        SpeechModelFolder going = SeeingAFileThatCannotBeOpened("first-decoder.bin");
        Assert.Equal(SpeechModelFiles.Unchecked, going.StandingOf(Model.Files[1]));

        await going.CheckAsync(Model, Cancel);

        Assert.Equal(SpeechModelFiles.Missing, going.StandingOf(Model.Files[1]));
        Assert.Empty(log.Lines);
    }

    [Fact(DisplayName = "BR-CD-039: a wrong file that cannot be deleted counts as missing instead of being read over and over, and is told of once")]
    public async Task AWrongFileThatCannotBeDeletedCountsAsMissing()
    {
        SpeechModel unremovable = new(new SpeechModelId("first"), "first+1", [new SpeechModelFile("version", MadeUpSpeechModels.Nowhere, Model.Files[0].Sha256, 1)], true);
        SpeechModelFolder kernel = At("/proc", new HandTurnedClock(new DateTimeOffset(File.GetLastWriteTimeUtc("/proc/version")).AddHours(1)));

        await kernel.CheckAsync(unremovable, Cancel);
        SpeechModelFiles after = kernel.StandingOf(unremovable);
        await kernel.CheckAsync(unremovable, Cancel);
        SpeechModelFetched? inTheWay = kernel.MakeWayFor(unremovable);

        Assert.False(kernel.Delete(unremovable));
        Assert.Equal(SpeechModelFiles.Missing, after);
        Assert.Single(log.Lines, line => line.Failure is not null);
        Assert.Equal(SpeechModelFailure.NotWritable, inTheWay?.Failure);
    }

    [Fact(DisplayName = "BR-CD-039: a folder standing in the place of a file is in the way of its model, and neither an empty place nor a file still being copied is")]
    public async Task AFolderInThePlaceOfAFileIsInTheWay()
    {
        HoldWrong("first-decoder.bin", sameLength: false, TimeSpan.Zero);
        await folder.CheckAsync(Model, Cancel);
        Assert.Null(folder.MakeWayFor(Model));

        tree.HoldingDirectory("first-encoder.bin");

        Assert.Equal(SpeechModelFailure.NotWritable, folder.MakeWayFor(Model)!.Failure);
        Assert.True(Directory.Exists(tree.Under("first-encoder.bin")));
    }

    [Fact(DisplayName = "BR-CD-039: a part put in place is checked already, takes the place of what stood there, and leaves no part")]
    public void APartPutInPlaceIsChecked()
    {
        tree.Holding("first-encoder.bin", 10).Holding("first-encoder.bin.part", MadeUpSpeechModels.Content("first-encoder.bin"));

        Assert.Equal(SpeechModelFetched.Whole, folder.Put(Model.Files[0]));
        Assert.Equal(["first-encoder.bin"], Files());
        Assert.Equal(SpeechModelFiles.Checked, folder.StandingOf(Model.Files[0]));
    }

    [Fact(DisplayName = "BR-CD-039: a part that cannot be put in place says the folder cannot be written")]
    public void APartThatCannotBePutInPlaceIsSaidSo()
        => Assert.Equal(SpeechModelFailure.NotWritable, folder.Put(Model.Files[0]).Failure);

    [Fact(DisplayName = "BR-CD-039: deleting a model takes its files and nothing else, and with none of them there it is as good as deleted")]
    public async Task DeletingAModelTakesItsFilesAndNothingElse()
    {
        Hold("first-encoder.bin");
        Hold("first-decoder.bin");
        Hold("second-encoder.bin");
        Hold("a file of someone else.bin");
        await folder.CheckAsync(Model, Cancel);

        Assert.True(folder.Delete(Model));
        Assert.True(folder.Delete(Model));

        Assert.Equal(["a file of someone else.bin", "second-encoder.bin"], Files());
        Assert.Equal(SpeechModelFiles.Missing, folder.StandingOf(Model));
    }

    [Fact(DisplayName = "BR-CD-039: deleting a model put in by hand as a link takes the link and leaves the file it leads to")]
    public async Task DeletingALinkLeavesWhatItLeadsTo()
    {
        Hold("first-encoder.bin");
        Hold("kept elsewhere.bin", MadeUpSpeechModels.Content("first-decoder.bin"), TimeSpan.FromHours(1));
        File.CreateSymbolicLink(tree.Under("first-decoder.bin"), tree.Under("kept elsewhere.bin"));
        await folder.CheckAsync(Model, Cancel);
        Assert.Equal(SpeechModelFiles.Checked, folder.StandingOf(Model));

        Assert.True(folder.Delete(Model));

        Assert.Equal(["kept elsewhere.bin"], Files());
    }

    [Fact(DisplayName = "BR-CD-039: the folder is made when it is not there, and one that cannot be made says it cannot be written")]
    public void TheFolderIsMadeWhenItIsNotThere()
    {
        tree.Holding("a file", 1);

        Assert.Null(At(tree.Under("made", "models")).Make());
        Assert.True(Directory.Exists(tree.Under("made", "models")));
        Assert.Equal(SpeechModelFailure.NotWritable, At(tree.Under("a file")).Make()!.Failure);
    }

    [Fact(DisplayName = "BR-CD-039: a link to the file published is checked as that file, and stays a link")]
    public async Task ALinkToTheFileIsCheckedAsThatFile()
    {
        Hold("first-encoder.bin");
        Hold("first-decoder.bin");
        File.Move(tree.Under("first-decoder.bin"), tree.Under("kept elsewhere.bin"));
        File.CreateSymbolicLink(tree.Under("a link to it.bin"), tree.Under("kept elsewhere.bin"));
        SpeechModelFolder linked = AnHourAfterLinking("first-decoder.bin", "a link to it.bin");

        await linked.CheckAsync(Model, Cancel);

        Assert.Equal(SpeechModelFiles.Checked, linked.StandingOf(Model));
        Assert.Equal("a link to it.bin", new FileInfo(tree.Under("first-decoder.bin")).LinkTarget);
        Assert.Empty(log.Lines);
    }

    [Theory(DisplayName = "BR-CD-039: a link that leads to no file, or back to itself, is the same as no file, and is left alone")]
    [InlineData("nothing is here.bin")]
    [InlineData("first-decoder.bin")]
    public async Task ALinkThatLeadsToNoFileIsTheSameAsNoFile(string target)
    {
        Hold("first-encoder.bin");
        SpeechModelFolder linked = AnHourAfterLinking("first-decoder.bin", target);

        await linked.CheckAsync(Model, Cancel);

        Assert.Equal(SpeechModelFiles.Missing, linked.StandingOf(Model));
        Assert.Null(linked.MakeWayFor(Model));
        Assert.Equal(target, new FileInfo(tree.Under("first-decoder.bin")).LinkTarget);
        Assert.Empty(log.Lines);
    }

    private SpeechModelFolder At(string path, TimeProvider? told = null) => new(new WordsHearingSettings { Models = path }, told ?? clock, log);

    private SpeechModelFolder AnHourAfterLinking(string name, string target)
    {
        FileSystemInfo link = File.CreateSymbolicLink(tree.Under(name), target);

        return At(tree.Root, new HandTurnedClock(new DateTimeOffset(link.LastWriteTimeUtc).AddHours(1)));
    }

    private SpeechModelFolder SeeingAFileThatCannotBeOpened(string name)
    {
        Hold(name);
        tree.HoldingDirectory("kept/elsewhere");
        Directory.CreateSymbolicLink(tree.Under("models"), tree.Under("kept", "elsewhere"));
        File.CreateSymbolicLink(tree.Under("models", name), $"../{name}");

        return At(tree.Under("models"));
    }

    private void Hold(string name, TimeSpan? ago = null) => Hold(name, MadeUpSpeechModels.Content(name), ago ?? TimeSpan.FromHours(1));

    private void HoldWrong(string name, bool sameLength, TimeSpan ago)
    {
        byte[] wrong = MadeUpSpeechModels.Content(name);
        wrong[0] ^= 1;

        Hold(name, sameLength ? wrong : wrong[..^1], ago);
    }

    private void Hold(string name, byte[] content, TimeSpan ago)
    {
        tree.Holding(name, content);
        File.SetLastWriteTimeUtc(tree.Under(name), clock.GetUtcNow().UtcDateTime - ago);
    }

    private string[] Files() => [.. Directory.EnumerateFiles(tree.Root).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];

    private sealed class ClockThatIsAsked(TimeProvider clock, Action asked) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            asked();

            return clock.GetUtcNow();
        }
    }
}
