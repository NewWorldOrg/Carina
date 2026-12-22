using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeSetOfferTests
{
    private static readonly IReadOnlyList<OutputRoot> Held = [new("primary"), new("spare")];

    private static readonly EncodeSet Standing = new(
        EncodeCodec.H264,
        EncodeEncoderChoice.Auto,
        EncodeResolution.AsSource,
        Deinterlace.EveryField,
        new OutputRoot("primary"));

    private static readonly EncodeSetOffer Offer = EncodeSetOffer.On(new EncodeSetGround(
        MachineCapabilities.Of(
            CardStanding.Usable,
            [Faculty.EncodeH264OnTheProcessor, Faculty.EncodeH264OnTheCard, Faculty.EncodeH265OnTheCard],
            string.Empty),
        CardKind.Nvenc,
        Held));

    private static readonly EncodeSetOffer ProcessorOnly = EncodeSetOffer.On(new EncodeSetGround(
        MachineCapabilities.Of(CardStanding.NodeMissing, [Faculty.EncodeH264OnTheProcessor], string.Empty),
        CardKind.Vaapi,
        Held));

    private static readonly EncodeSetDraft NothingAsked = new(null, null, null, null, null);

    [Fact(DisplayName = "a machine offers the codecs it can make, the encoders it has with what each can make, and the roots it holds")]
    public void AMachineOffersWhatItCanMake()
    {
        Assert.Equal([EncodeCodec.H264, EncodeCodec.H265], Offer.Codecs);
        Assert.Equal(
            [EncodeEncoderChoice.Auto, EncodeEncoderChoice.Software, EncodeEncoderChoice.Nvenc],
            Offer.Encoders.Select(each => each.Encoder));
        Assert.Equal([EncodeCodec.H264, EncodeCodec.H265], Offer.Encoders[0].Codecs);
        Assert.Equal([EncodeCodec.H264], Offer.Encoders[1].Codecs);
        Assert.Equal([EncodeCodec.H264, EncodeCodec.H265], Offer.Encoders[2].Codecs);
        Assert.Equal(Held, Offer.OutputRoots);
    }

    [Fact(DisplayName = "a machine without a usable card offers no card encoder")]
    public void AMachineWithoutAUsableCardOffersNoCardEncoder()
    {
        Assert.Equal([EncodeCodec.H264], ProcessorOnly.Codecs);
        Assert.Equal([EncodeEncoderChoice.Auto, EncodeEncoderChoice.Software], ProcessorOnly.Encoders.Select(each => each.Encoder));
    }

    [Fact(DisplayName = "a set that asks for nothing is refused nothing")]
    public void ASetThatAsksForNothingIsRefusedNothing()
        => Assert.Empty(Offer.WhatRefuses(NothingAsked, Standing));

    [Fact(DisplayName = "a set is taken when the machine makes the codec with the encoder and holds the root")]
    public void ASetIsTakenWhenTheMachineMakesIt()
        => Assert.Empty(Offer.WhatRefuses(
            new EncodeSetDraft(EncodeCodec.H265, EncodeEncoderChoice.Nvenc, EncodeResolution.Hd, Deinterlace.Leave, "spare"),
            Standing));

    [Fact(DisplayName = "a set is refused each value that is none of those named")]
    public void ASetIsRefusedEachValueThatIsNoneOfThoseNamed()
        => Assert.Equal(
            [
                EncodeSetRefusal.CodecUnknown,
                EncodeSetRefusal.EncoderUnknown,
                EncodeSetRefusal.ResolutionUnknown,
                EncodeSetRefusal.DeinterlaceUnknown,
            ],
            Offer.WhatRefuses(
                new EncodeSetDraft((EncodeCodec)99, (EncodeEncoderChoice)99, (EncodeResolution)99, (Deinterlace)99, null),
                Standing));

    [Fact(DisplayName = "a set is refused an encoder this machine does not offer")]
    public void ASetIsRefusedAnEncoderThisMachineDoesNotOffer()
        => Assert.Equal(
            [EncodeSetRefusal.EncoderNotOffered],
            Offer.WhatRefuses(NothingAsked with { Encoder = EncodeEncoderChoice.Vaapi }, Standing));

    [Fact(DisplayName = "a set is refused a codec nothing on this machine makes")]
    public void ASetIsRefusedACodecNothingOnThisMachineMakes()
        => Assert.Equal(
            [EncodeSetRefusal.CodecNotOffered],
            ProcessorOnly.WhatRefuses(NothingAsked with { Codec = EncodeCodec.H265 }, Standing));

    [Fact(DisplayName = "a set is refused a codec the chosen encoder does not make, whichever of the two was asked for")]
    public void ASetIsRefusedACodecTheChosenEncoderDoesNotMake()
    {
        Assert.Equal(
            [EncodeSetRefusal.CodecNotOfferedByTheEncoder],
            Offer.WhatRefuses(NothingAsked with { Codec = EncodeCodec.H265 }, Standing with { Encoder = EncodeEncoderChoice.Software }));
        Assert.Equal(
            [EncodeSetRefusal.CodecNotOfferedByTheEncoder],
            Offer.WhatRefuses(NothingAsked with { Encoder = EncodeEncoderChoice.Software }, Standing with { Codec = EncodeCodec.H265 }));
    }

    [Fact(DisplayName = "a codec that stands but is no longer made does not refuse a set that leaves the encoding alone")]
    public void WhatStandsIsNotJudgedAgainWhenLeftAlone()
        => Assert.Empty(ProcessorOnly.WhatRefuses(
            NothingAsked with { Resolution = EncodeResolution.Hd },
            Standing with { Codec = EncodeCodec.H265, Encoder = EncodeEncoderChoice.Vaapi }));

    [Theory]
    [InlineData("somewhere-else")]
    [InlineData("Primary")]
    [InlineData("")]
    [InlineData("../primary")]
    public void ASetIsRefusedARootThisProcessDoesNotHold(string root)
        => Assert.Equal(
            [EncodeSetRefusal.OutputRootNotOffered],
            Offer.WhatRefuses(NothingAsked with { OutputRoot = root }, Standing));

    [Fact(DisplayName = "what was asked is laid over what stands, one choice at a time")]
    public void WhatWasAskedIsLaidOverWhatStands()
        => Assert.Equal(
            new EncodeSet(EncodeCodec.H264, EncodeEncoderChoice.Nvenc, EncodeResolution.AsSource, Deinterlace.Leave, new OutputRoot("spare")),
            (NothingAsked with { Encoder = EncodeEncoderChoice.Nvenc, Deinterlace = Deinterlace.Leave, OutputRoot = "spare" }).Over(Standing));
}
