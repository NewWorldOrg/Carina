namespace Carina.Architecture.Tests;

public sealed class EncodeCutRuleTests
{
    [Fact(DisplayName = "nothing in the encode feature shortens an artefact, so a break that was marked leaves the artefact the length it would have been had nothing been marked; the one place that cuts is the quality measurement, which cuts samples it throws away")]
    public void NothingInTheEncodeFeatureShortensAnArtefact()
        => Assert.Equal(
            [
                "/Carina.Infrastructure/Encodings/FfmpegQualityInvocation.cs \"-frames:v\"",
                "/Carina.Infrastructure/Encodings/FfmpegQualityInvocation.cs \"-t\"",
                "/Carina.Infrastructure/Encodings/FfmpegQualityInvocation.cs trim=",
            ],
            EncodeCutRules.WhatShortensAnOutput(RepositoryLayout.SourceDirectory));

    [Fact(DisplayName = "what the quality measurement cuts never becomes an artefact: every file it writes is under a name of a measurement, and it names no artefact")]
    public void WhatTheQualityMeasurementCutsNeverBecomesAnArtefact()
    {
        string measurer = File.ReadAllText(Path.Combine(
            RepositoryLayout.SourceDirectory,
            "Carina.Infrastructure",
            "Encodings",
            "EncodeQualityMeasurer.cs"));

        Assert.Contains("EncodeQualityRoom.Place(", measurer, StringComparison.Ordinal);
        Assert.DoesNotContain("EncodeFileName.Artefact(", measurer, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Move", measurer, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFeatureIsOnDiskForThatTripWireToRead()
    {
        IReadOnlyList<string> feature = EncodeCutRules.FilesInTheFeature(RepositoryLayout.SourceDirectory);

        Assert.Contains("/Carina.Infrastructure/Encodings/FfmpegEncodeInvocation.cs", feature, StringComparer.Ordinal);
        Assert.Contains("/Carina.Infrastructure/Encodings/EncodeJobRunner.cs", feature, StringComparer.Ordinal);
        Assert.Contains("/Carina.Infrastructure/Encodings/ChapterMetadataFile.cs", feature, StringComparer.Ordinal);
        Assert.True(feature.Count >= 40, $"the trip wire read {feature.Count} file(s) of the feature");
    }
}
