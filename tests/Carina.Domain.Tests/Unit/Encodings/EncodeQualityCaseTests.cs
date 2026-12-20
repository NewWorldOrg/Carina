using Carina.Domain.Encodings;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualityCaseTests
{
    [Theory(DisplayName = "what a card encodes is measured, and what the processor encodes is the baseline's own kind and is not")]
    [InlineData(EncodeEncoder.Nvenc, true)]
    [InlineData(EncodeEncoder.Vaapi, true)]
    [InlineData(EncodeEncoder.Software, false)]
    public void WhatACardEncodesIsMeasured(EncodeEncoder encoder, bool measured)
        => Assert.Equal(measured, Case(encoder).IsMeasured);

    [Fact(DisplayName = "two cases are the same when the programme, the encoder, the codec, the size and the fields all are")]
    public void TwoCasesAreTheSameWhenEverythingIs()
    {
        Assert.Equal(Case(EncodeEncoder.Nvenc), Case(EncodeEncoder.Nvenc));
        Assert.NotEqual(Case(EncodeEncoder.Nvenc), Case(EncodeEncoder.Vaapi));
        Assert.NotEqual(Case(EncodeEncoder.Nvenc), Case(EncodeEncoder.Nvenc, "7.0"));
        Assert.NotEqual(
            Case(EncodeEncoder.Nvenc),
            new EncodeQualityCase("6.1", EncodeEncoder.Nvenc, EncodeCodec.H265, EncodeResolution.Hd, Deinterlace.EveryField));
    }

    [Fact(DisplayName = "a case measured with another revision of the arguments is another case of the same shape, and its baseline keeps the revision")]
    public void ACaseOfAnotherRevisionIsAnotherCaseOfTheSameShape()
    {
        EncodeQualityCase first = Case(EncodeEncoder.Nvenc);
        EncodeQualityCase second = first with { Revision = 2 };

        Assert.Equal(EncodeQualityCase.FirstRevision, first.Revision);
        Assert.NotEqual(first, second);
        Assert.True(first.IsOfTheShapeOf(second));
        Assert.True(first.IsOfTheShapeOf(Case(EncodeEncoder.Nvenc, "7.0")));
        Assert.False(first.IsOfTheShapeOf(Case(EncodeEncoder.Vaapi)));
        Assert.Equal(2, second.Baseline.Revision);
        Assert.Throws<ArgumentOutOfRangeException>(() => first with { Revision = 0 });
    }

    [Theory(DisplayName = "a version is a short name with no space around it")]
    [InlineData("")]
    [InlineData(" 6.1")]
    [InlineData("6.1 ")]
    public void AVersionIsAShortName(string version)
        => Assert.ThrowsAny<ArgumentException>(() => Case(EncodeEncoder.Nvenc, version));

    [Fact(DisplayName = "a version longer than the column that keeps it is refused")]
    public void AVersionLongerThanItsColumnIsRefused()
        => Assert.Throws<ArgumentException>(() => Case(EncodeEncoder.Nvenc, new string('6', EncodeQualityCase.LongestVersion + 1)));

    [Fact(DisplayName = "the profile a trial encodes with is the case's own codec, size and fields at the rate handed in")]
    public void TheProfileATrialEncodesWithIsTheCasesOwn()
    {
        EncodeRate rate = EncodeRate.Unmeasured().With(new ConstantQuantiser(22));

        EncodeProfile profile = Case(EncodeEncoder.Nvenc).Encoding(rate, new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(
            (EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField, 22, EncodeProfileDefaults.RateFactor),
            (profile.Codec, profile.Resolution, profile.Deinterlace, profile.VaapiRateControl.Quantiser, profile.SoftwareRateControl.RateFactor));
    }

    [Fact(DisplayName = "the baseline of a case is H.264 on the processor at the same size and fields, whatever the case encodes")]
    public void TheBaselineOfACaseIsH264OnTheProcessor()
        => Assert.Equal(
            new EncodeQualityCase("6.1", EncodeEncoder.Software, EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.EveryField),
            Case(EncodeEncoder.Nvenc).Baseline);

    private static EncodeQualityCase Case(EncodeEncoder encoder, string version = "6.1")
        => new(version, encoder, EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField);
}
