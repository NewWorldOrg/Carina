namespace Carina.Architecture.Tests;

public sealed class FfmpegArgumentRuleTests
{
    private static readonly string[] Builders =
    [
        "/Carina.Infrastructure/Encodings/FfmpegCaptionTrackInvocation.cs",
        "/Carina.Infrastructure/Encodings/FfmpegChapterRewriteInvocation.cs",
        "/Carina.Infrastructure/Encodings/FfmpegEncodeInvocation.cs",
        "/Carina.Infrastructure/Encodings/FfmpegQualityInvocation.cs",
        "/Carina.Infrastructure/Encodings/FfprobeHeadInvocation.cs",
        "/Carina.Infrastructure/Encodings/FfprobeLengthInvocation.cs",
        "/Carina.Infrastructure/Machines/FacultyInvocation.cs",
        "/Carina.Infrastructure/Machines/NvencProbeInvocation.cs",
        "/Carina.Infrastructure/Machines/VaapiProbeInvocation.cs",
        "/Carina.Infrastructure/Segments/FfmpegLearningInvocation.cs",
        "/Carina.Infrastructure/Segments/FfmpegPicturesInvocation.cs",
        "/Carina.Infrastructure/Segments/FfmpegReducedCopyInvocation.cs",
        "/Carina.Infrastructure/Segments/FfmpegWordsInvocation.cs",
        "/Carina.Infrastructure/Segments/WhisperInvocation.cs",
        "/Carina.Infrastructure/Streaming/FfmpegCaptionInvocation.cs",
        "/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs",
        "/Carina.Infrastructure/Streaming/FfmpegPlaybackInvocation.cs",
        "/Carina.Infrastructure/Streaming/FfprobeInvocation.cs",
        "/Carina.Infrastructure/Thumbnails/FfmpegInvocation.cs",
    ];

    private static readonly string[] Inventory =
    [
        "/Carina.Infrastructure/Encodings/FfmpegEncodeInvocation.cs string.Join(",
        "/Carina.Infrastructure/Encodings/FfmpegEncodeInvocation.cs {ordinal}",
        "/Carina.Infrastructure/Encodings/FfmpegEncodeInvocation.cs {programNumber}",
        "/Carina.Infrastructure/Encodings/FfmpegQualityInvocation.cs string.Join(",
        "/Carina.Infrastructure/Encodings/FfmpegQualityInvocation.cs {SamePace}",
        "/Carina.Infrastructure/Encodings/FfmpegQualityInvocation.cs {lead}",
        "/Carina.Infrastructure/Encodings/FfmpegQualityInvocation.cs {source}",
        "/Carina.Infrastructure/Segments/FfmpegLearningInvocation.cs {Stereo}",
        "/Carina.Infrastructure/Segments/FfmpegLearningInvocation.cs {programNumber}",
        "/Carina.Infrastructure/Segments/FfmpegPicturesInvocation.cs {Height}",
        "/Carina.Infrastructure/Segments/FfmpegPicturesInvocation.cs {Seconds(asked.Between)}",
        "/Carina.Infrastructure/Segments/FfmpegPicturesInvocation.cs {Width}",
        "/Carina.Infrastructure/Segments/FfmpegPicturesInvocation.cs {programNumber}",
        "/Carina.Infrastructure/Segments/FfmpegReducedCopyInvocation.cs {copy.PathOf(file)}",
        "/Carina.Infrastructure/Segments/FfmpegWordsInvocation.cs {programNumber}",
        "/Carina.Infrastructure/Streaming/FfmpegCaptionInvocation.cs {programNumber}",
        "/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs string.Join(",
        "/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs {descriptor}",
        "/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs {kilobitsPerSecond}",
        "/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs {ordinal}",
        "/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs {programNumber}",
        "/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs {rate.Denominator}",
        "/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs {rate.Numerator}",
        "/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs {size.Height}",
        "/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs {size.Width}",
        "/Carina.Infrastructure/Thumbnails/FfmpegInvocation.cs {FramesLookedAt}",
        "/Carina.Infrastructure/Thumbnails/FfmpegInvocation.cs {Scaled(width)}",
        "/Carina.Infrastructure/Thumbnails/FfmpegInvocation.cs {programNumber}",
        "/Carina.Infrastructure/Thumbnails/FfmpegInvocation.cs {width}",
    ];

    private static readonly string[] WordsForTextSomebodyElseWrote =
    [
        "Programme",
        "programme",
        "Channel",
        "channel",
        "Service",
        "service",
        "Title",
        "title",
        "Name",
        "name",
        "Summary",
        "summary",
        "Description",
        "description",
        "User",
        "user",
        "Query",
        "query",
        "Request",
        "request",
    ];

    private static IEnumerable<string> Fillers
        => Inventory.Select(entry => entry[(entry.IndexOf(' ', StringComparison.Ordinal) + 1)..]);

    [Fact]
    public void EveryPlaceThisRepositoryBuildsACommandLineForAnotherProgrammeIsOneOfThese()
    {
        Assert.Equal(Builders, FfmpegArgumentRules.BuildersOfACommandLine(RepositoryLayout.SourceDirectory));
    }

    [Fact]
    public void EveryValueThatReachesACommandLineIsWrittenDownHere()
    {
        Assert.Equal(Inventory, FfmpegArgumentRules.WhatFillsACommandLine(RepositoryLayout.SourceDirectory));
    }

    [Fact]
    public void NothingFillingACommandLineIsNamedForTextSomebodyElseWrote()
    {
        Assert.All(
            Fillers,
            filler => Assert.DoesNotContain(
                WordsForTextSomebodyElseWrote,
                word => filler.Contains(word, StringComparison.Ordinal)));
    }

    [Fact]
    public void NoCommandLineIsBuiltByAddingOnePieceOfTextToAnother()
    {
        Assert.DoesNotContain("+", Fillers);
    }

    [Fact]
    public void TheOnlyThingPutTogetherIsTheFilterChainAndItIsPutTogetherOutOfSteps()
    {
        Assert.Equal(
            [
                "/Carina.Infrastructure/Encodings/FfmpegEncodeInvocation.cs string.Join(",
                "/Carina.Infrastructure/Encodings/FfmpegQualityInvocation.cs string.Join(",
                "/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs string.Join(",
            ],
            Inventory.Where(entry => entry.EndsWith("string.Join(", StringComparison.Ordinal)).ToArray());

        foreach (string builder in new[]
        {
            Path.Combine(RepositoryLayout.SourceDirectory, "Carina.Infrastructure", "Encodings", "FfmpegEncodeInvocation.cs"),
            Path.Combine(RepositoryLayout.SourceDirectory, "Carina.Infrastructure", "Streaming", "FfmpegLiveInvocation.cs"),
        })
        {
            Assert.Contains("return string.Join(',', steps);", File.ReadAllText(builder), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheOnePlaceThatAsksAStreamAboutItselfFillsNothingIn()
    {
        Assert.DoesNotContain(Inventory, entry => entry.Contains("Ffprobe", StringComparison.Ordinal));
    }

    [Fact]
    public void TheOnlyPlaceThatNamesASubtitleCanvasIsTheLiveBuilderAndItFillsItFromAMeasuredSizeAlone()
    {
        Assert.Equal(
            ["/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs -canvas_size"],
            FfmpegArgumentRules.WhatSetsASubtitleCanvas(RepositoryLayout.SourceDirectory));

        string source = File.ReadAllText(Path.Combine(
            RepositoryLayout.SourceDirectory,
            "Carina.Infrastructure",
            "Streaming",
            "FfmpegLiveInvocation.cs"));

        Assert.Contains("internal static string Canvas(VideoSize size)", source, StringComparison.Ordinal);
        Assert.Contains("Canvas(attributes.Size)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOnlyPlaceThatNamesAFontIsTheLiveBuilderAndItNamesTheFacesTheImageInstallsAsOneConstant()
    {
        Assert.Equal(
            ["/Carina.Infrastructure/Streaming/FfmpegLiveInvocation.cs -font"],
            FfmpegArgumentRules.WhatNamesAFont(RepositoryLayout.SourceDirectory));

        string source = File.ReadAllText(Path.Combine(
            RepositoryLayout.SourceDirectory,
            "Carina.Infrastructure",
            "Streaming",
            "FfmpegLiveInvocation.cs"));

        Assert.Contains("public const string Font = \"Denpa Font,Noto Sans CJK JP\";", source, StringComparison.Ordinal);
        Assert.Contains("\"-font\",\n                Font,", source, StringComparison.Ordinal);
    }

    [Fact]
    public void NoCommandIsHandedOverAsOnePieceOfTextForSomethingElseToReadAgain()
    {
        Assert.Empty(FfmpegArgumentRules.WhatCouldMakeACommandBeReadAgainAsText(RepositoryLayout.SourceDirectory));
    }
}
