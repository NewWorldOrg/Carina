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

    private readonly SpeechModelFolder folder;

    public SpeechModelFolderTests() => folder = new SpeechModelFolder(new WordsHearingSettings { Models = tree.Root }, log);

    public void Dispose() => tree.Dispose();

    [Fact(DisplayName = "a model is missing until every file of it is there, unchecked until each was read, and checked once each holds what was published")]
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

    [Theory(DisplayName = "a file of another length, or of the same length holding something else, is deleted, and the other file stays")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWrongFileIsDeleted(bool sameLength)
    {
        byte[] wrong = MadeUpSpeechModels.Content("first-decoder.bin");
        wrong[0] ^= 1;
        Hold("first-encoder.bin");
        tree.Holding("first-decoder.bin", sameLength ? wrong : wrong[..^1]);

        await folder.CheckAsync(Model, Cancel);

        Assert.Equal(["first-encoder.bin"], Files());
        Assert.Equal(SpeechModelFiles.Missing, folder.StandingOf(Model));
        Assert.Contains("first-decoder.bin", Assert.Single(log.Lines, line => line.Level is LogLevel.Warning).Line, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a file replaced after it was checked is checked again, and one taken away is missing at once")]
    public async Task AFileReplacedIsCheckedAgain()
    {
        Hold("first-encoder.bin");
        Hold("first-decoder.bin");
        await folder.CheckAsync(Model, Cancel);

        tree.Holding("first-decoder.bin", MadeUpSpeechModels.Content("something longer than before.bin"));
        Assert.Equal(SpeechModelFiles.Unchecked, folder.StandingOf(Model));

        File.Delete(tree.Under("first-decoder.bin"));
        Assert.Equal(SpeechModelFiles.Missing, folder.StandingOf(Model));
    }

    [Fact(DisplayName = "a wrong file that cannot be deleted counts as missing instead of being read over and over, and is told of once")]
    public async Task AWrongFileThatCannotBeDeletedCountsAsMissing()
    {
        SpeechModel unremovable = new(new SpeechModelId("first"), "first+1", [new SpeechModelFile("version", MadeUpSpeechModels.Nowhere, Model.Files[0].Sha256, 1)], true);
        SpeechModelFolder kernel = new(new WordsHearingSettings { Models = "/proc" }, log);

        await kernel.CheckAsync(unremovable, Cancel);
        SpeechModelFiles after = kernel.StandingOf(unremovable);
        await kernel.CheckAsync(unremovable, Cancel);
        kernel.Delete(unremovable);

        Assert.Equal(SpeechModelFiles.Missing, after);
        Assert.Single(log.Lines, line => line.Failure is not null);
    }

    [Fact(DisplayName = "a part put in place is checked already, takes the place of what stood there, and leaves no part")]
    public void APartPutInPlaceIsChecked()
    {
        tree.Holding("first-encoder.bin", 10).Holding("first-encoder.bin.part", MadeUpSpeechModels.Content("first-encoder.bin"));

        Assert.Equal(SpeechModelFetched.Whole, folder.Put(Model.Files[0]));
        Assert.Equal(["first-encoder.bin"], Files());
        Assert.Equal(SpeechModelFiles.Checked, folder.StandingOf(Model.Files[0]));
    }

    [Fact(DisplayName = "a part that cannot be put in place says the folder cannot be written")]
    public void APartThatCannotBePutInPlaceIsSaidSo()
        => Assert.Equal(SpeechModelFailure.NotWritable, folder.Put(Model.Files[0]).Failure);

    [Fact(DisplayName = "deleting a model takes its files and nothing else")]
    public async Task DeletingAModelTakesItsFilesAndNothingElse()
    {
        Hold("first-encoder.bin");
        Hold("first-decoder.bin");
        Hold("second-encoder.bin");
        Hold("a file of someone else.bin");
        await folder.CheckAsync(Model, Cancel);

        folder.Delete(Model);

        Assert.Equal(["a file of someone else.bin", "second-encoder.bin"], Files());
        Assert.Equal(SpeechModelFiles.Missing, folder.StandingOf(Model));
    }

    [Fact(DisplayName = "the folder is made when it is not there, and one that cannot be made says it cannot be written")]
    public void TheFolderIsMadeWhenItIsNotThere()
    {
        tree.Holding("a file", 1);

        Assert.Null(new SpeechModelFolder(new WordsHearingSettings { Models = tree.Under("made", "models") }, log).Make());
        Assert.True(Directory.Exists(tree.Under("made", "models")));
        Assert.Equal(SpeechModelFailure.NotWritable, new SpeechModelFolder(new WordsHearingSettings { Models = tree.Under("a file") }, log).Make()!.Failure);
    }

    private void Hold(string name) => tree.Holding(name, MadeUpSpeechModels.Content(name));

    private string[] Files() => [.. Directory.EnumerateFiles(tree.Root).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];
}
