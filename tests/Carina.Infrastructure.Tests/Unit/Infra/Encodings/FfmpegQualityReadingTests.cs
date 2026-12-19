using Carina.Domain.Encodings;
using Carina.Infrastructure.Encodings;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class FfmpegQualityReadingTests
{
    [Fact(DisplayName = "the reading of the picture is the luma the comparison printed last")]
    public void TheReadingIsTheLumaPrintedLast()
    {
        const string Complained = """
            Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'made':
              Stream #0:0: Video: hevc
            [Parsed_psnr_5 @ 0x5581] PSNR y:41.07 u:45.00 v:46.00 average:42.10 min:37.20 max:50.10
            [Parsed_psnr_5 @ 0x5581] PSNR y:44.75 u:47.12 v:47.90 average:45.38 min:39.07 max:51.22
            """;

        Assert.Equal(44.75, FfmpegQualityReading.Luma(Complained));
    }

    [Theory(DisplayName = "a comparison that printed no reading, or one that is no number, reads as nothing")]
    [InlineData("")]
    [InlineData("Conversion failed!")]
    [InlineData("[Parsed_psnr_5 @ 0x5581] PSNR y:inf u:inf v:inf average:inf min:inf max:inf")]
    [InlineData("[Parsed_psnr_5 @ 0x5581] PSNR y:nan u:nan")]
    public void AComparisonThatPrintedNoReadingReadsAsNothing(string complained)
        => Assert.Null(FfmpegQualityReading.Luma(complained));

    [Theory(DisplayName = "the version is the word after the programme's name on the line that names it")]
    [InlineData("ffmpeg version 6.1.6 Copyright (c) 2000-2026 the FFmpeg developers\nbuilt with gcc", "6.1.6")]
    [InlineData("ffmpeg version n7.1-12-gabcdef0 Copyright", "n7.1-12-gabcdef0")]
    [InlineData("ffmpeg version 6.1.6-0ubuntu1\n", "6.1.6-0ubuntu1")]
    public void TheVersionIsTheWordAfterTheName(string said, string version)
        => Assert.Equal(version, FfmpegQualityReading.Version(said));

    [Fact(DisplayName = "an answer that names no version, or one too long to keep, reads as a version unread")]
    public void AnAnswerThatNamesNoVersionReadsAsUnread()
    {
        Assert.Equal(EncodeQualityCase.VersionUnread, FfmpegQualityReading.Version(string.Empty));
        Assert.Equal(EncodeQualityCase.VersionUnread, FfmpegQualityReading.Version("something else entirely"));
        Assert.Equal(
            EncodeQualityCase.VersionUnread,
            FfmpegQualityReading.Version("ffmpeg version " + new string('9', EncodeQualityCase.LongestVersion + 1)));
    }
}
