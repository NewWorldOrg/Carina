using System.Text.RegularExpressions;

namespace Carina.Architecture.Tests;

public sealed partial class SpeechModelImageRuleTests
{
    private static readonly string Segments = Path.Combine(RepositoryLayout.SourceDirectory, "Carina.Infrastructure", "Segments");

    [Fact]
    public void TheImageMakesTheFolderOfTheModelsWritableByTheAppAndTheReadmeNamesIt()
    {
        string folder = Named(ModelsFolder(), "WordsHearingSettings.cs");

        Assert.Contains(
            Folders().Matches(Text("Dockerfile")),
            made => made.Groups["folders"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(folder));
        Assert.Contains($"`{folder}`", Text("README.md"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheImageCarriesNoModelAndTheNoticesNameTheRevisionTheAppDownloads()
    {
        string revision = Named(Revision(), "KnownSpeechModels.cs");
        string file = Named(ModelFile(), "KnownSpeechModels.cs");

        Assert.DoesNotContain(file, Text("Dockerfile"), StringComparison.Ordinal);
        Assert.DoesNotContain(revision, Text("Dockerfile"), StringComparison.Ordinal);
        Assert.Contains(revision, Text("THIRD-PARTY-NOTICES.md"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheReadmeSaysWhichFileOfWhichRevisionIsPlacedByHand()
    {
        string revision = Named(Revision(), "KnownSpeechModels.cs");
        string file = Named(ModelFile(), "KnownSpeechModels.cs");

        Assert.Contains($"[`{file}.bin`](https://huggingface.co/ggerganov/whisper.cpp/resolve/{revision}/{file}.bin)", Text("README.md"), StringComparison.Ordinal);
    }

    private static string Text(string file) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, file));

    private static string Named(Regex declaration, string file)
    {
        Match declared = declaration.Match(File.ReadAllText(Path.Combine(Segments, file)));

        Assert.True(declared.Success, $"{file} no longer declares what '{declaration}' reads.");

        return declared.Groups["value"].Value;
    }

    [GeneratedRegex("ModelsBesideTheImage = \"(?<value>[^\"]+)\"")]
    private static partial Regex ModelsFolder();

    [GeneratedRegex("WhisperRevision = \"(?<value>[^\"]+)\"")]
    private static partial Regex Revision();

    [GeneratedRegex("WhisperFile = \"(?<value>[^\"]+)\"")]
    private static partial Regex ModelFile();

    [GeneratedRegex("install -d -o 10001 -g 10001 -m 0770 (?<folders>[^\n&]+)")]
    private static partial Regex Folders();
}
