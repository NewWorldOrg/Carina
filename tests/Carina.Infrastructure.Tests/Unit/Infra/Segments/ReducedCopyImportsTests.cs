using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class ReducedCopyImportsTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly TempTree shelf = new();

    private readonly HeardOf<ReducedCopyImports> heard = new();

    private readonly ServiceProvider provider = new ServiceCollection()
        .AddSingleton<ILearningExtractionRepository>(new HeldLearningExtractions())
        .AddSingleton<ILearningDataRepository>(new HeldLearningData())
        .BuildServiceProvider();

    public void Dispose()
    {
        provider.Dispose();
        shelf.Dispose();
    }

    [Fact(DisplayName = "a copy that lacks a file is warned about with its directory and what it lacks, and nothing thrown is attached")]
    public async Task ACopyThatLacksAFileIsWarnedAbout()
    {
        string directory = ReducedCopies.Write(shelf.Root, "lacking", new CopyDescription(), ReducedCopy.Frames);

        Assert.Null(await Imports().ClaimNextAsync(Cancel));

        HeardLine line = Assert.Single(heard.Saying("is not imported"));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Null(line.Thrown);
        Assert.Equal(directory, line.Value("Directory"));
        Assert.Contains(ReducedCopy.Frames, Assert.IsType<string>(line.Value("Reason")), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a copy whose description cannot be read is warned about with what the reading threw")]
    public async Task ACopyWhoseDescriptionCannotBeReadCarriesWhatWasThrown()
    {
        string directory = ReducedCopies.Write(shelf.Root, "garbled", new CopyDescription());
        File.WriteAllText(Path.Combine(directory, ReducedCopy.Manifest), "{ not json");

        Assert.Null(await Imports().ClaimNextAsync(Cancel));

        HeardLine line = Assert.Single(heard.Saying("is not imported"));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.IsType<InvalidDataException>(line.Thrown);
        Assert.Equal(directory, line.Value("Directory"));
    }

    [Fact(DisplayName = "a reading that breaks off is an error with the directory and what was thrown, the copy behind it is still claimed, and the broken one is not read again")]
    public async Task AReadingThatBreaksOffIsAnErrorAndTheCopyBehindItIsStillClaimed()
    {
        string broken = ReducedCopies.Write(shelf.Root, "a-broken", new CopyDescription());
        string sound = ReducedCopies.Write(shelf.Root, "b-sound", new CopyDescription());
        var thrown = new NotSupportedException("no such thing");
        List<string> read = [];
        ReducedCopyImports imports = Imports(directory =>
        {
            read.Add(directory);

            return directory == broken ? throw thrown : ReducedCopyReader.Read(directory);
        });

        ReducedCopy? claimed = await imports.ClaimNextAsync(Cancel);
        await imports.ClaimNextAsync(Cancel);

        Assert.Equal(sound, claimed?.Directory);
        Assert.Single(read, broken);
        HeardLine line = Assert.Single(heard.Lines, line => line.Level >= LogLevel.Warning);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Same(thrown, line.Thrown);
        Assert.Equal(broken, line.Value("Directory"));
    }

    [Fact(DisplayName = "a shelf that cannot be listed is warned about once while it lasts, with what the listing threw")]
    public async Task AShelfThatCannotBeListedIsWarnedAboutOnce()
    {
        string nowhere = Path.Combine(shelf.Root, "nowhere");
        ReducedCopyImports imports = new(
            new LearningImportSettings { ImportFrom = nowhere },
            new HeldImporter(Records(), DateTime.UnixEpoch),
            Records(),
            TimeProvider.System,
            heard);

        Assert.Null(await imports.ClaimNextAsync(Cancel));
        Assert.Null(await imports.ClaimNextAsync(Cancel));

        HeardLine line = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.IsType<DirectoryNotFoundException>(line.Thrown);
        Assert.Equal(nowhere, line.Value("Shelf"));
    }

    [Fact(DisplayName = "a shelf that can be listed again after it could not says so once, and a shelf that was always listed says nothing of it")]
    public async Task AShelfThatCanBeListedAgainSaysSoOnce()
    {
        string late = Path.Combine(shelf.Root, "late");
        HeardOf<ReducedCopyImports> always = new();
        ReducedCopyImports imports = Over(late, heard);

        await imports.ClaimNextAsync(Cancel);
        Directory.CreateDirectory(late);
        await imports.ClaimNextAsync(Cancel);
        await imports.ClaimNextAsync(Cancel);
        await Over(late, always).ClaimNextAsync(Cancel);

        Assert.Equal([LogLevel.Warning, LogLevel.Information], heard.Saying("listed").Select(line => line.Level));
        HeardLine back = heard.Saying("listed")[1];
        Assert.Contains("can be listed again", back.Text, StringComparison.Ordinal);
        Assert.Null(back.Thrown);
        Assert.Equal(late, back.Value("Shelf"));
        Assert.Empty(always.Saying("listed"));
    }

    private ReducedCopyImports Over(string from, HeardOf<ReducedCopyImports> said)
        => new(
            new LearningImportSettings { ImportFrom = from },
            new HeldImporter(Records(), DateTime.UnixEpoch),
            Records(),
            TimeProvider.System,
            said);

    private ReducedCopyImports Imports(Func<string, ReducedCopyRead>? reader = null)
        => new(
            new LearningImportSettings { ImportFrom = shelf.Root },
            new HeldImporter(Records(), DateTime.UnixEpoch),
            Records(),
            TimeProvider.System,
            heard,
            reader);

    private LearningRecords Records() => new(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);
}
