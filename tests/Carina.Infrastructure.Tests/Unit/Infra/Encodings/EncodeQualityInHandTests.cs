using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Encodings;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualityInHandTests
{
    private static readonly OutputRoot Encodes = new("encodes");

    private static readonly EncodeQualityCase OnTheCard = new(
        "6.1",
        EncodeEncoder.Nvenc,
        EncodeCodec.H265,
        EncodeResolution.AsSource,
        Deinterlace.EveryField);

    [Fact(DisplayName = "one measurement is in hand at a time, and the next begins once it has ended")]
    public void OneMeasurementIsInHandAtATime()
    {
        var inHand = new EncodeQualityInHand();

        bool first = inHand.Begin(OnTheCard, Encodes);
        bool second = inHand.Begin(OnTheCard, Encodes);
        inHand.End();
        bool third = inHand.Begin(OnTheCard, Encodes);

        Assert.True(first);
        Assert.False(second);
        Assert.True(third);
    }

    [Fact(DisplayName = "what is being measured is told while it runs and not after")]
    public void WhatIsBeingMeasuredIsToldWhileItRuns()
    {
        var inHand = new EncodeQualityInHand();

        Assert.Null(inHand.Measuring);
        inHand.Begin(OnTheCard, Encodes);
        Assert.Equal(OnTheCard, inHand.Measuring);
        inHand.End();
        Assert.Null(inHand.Measuring);
    }

    [Fact(DisplayName = "every file a measurement may write is declared under its root while it runs, and none are once it has ended")]
    public void EveryFileAMeasurementMayWriteIsDeclaredWhileItRuns()
    {
        var inHand = new EncodeQualityInHand();

        inHand.Begin(OnTheCard, Encodes);
        IReadOnlyList<DeclaredFile> during = inHand.Declared;
        inHand.End();

        Assert.Equal(
            EncodeFileName.OfAMeasurement.Select(name => new DeclaredFile(Encodes, name.Value)),
            during);
        Assert.Empty(inHand.Declared);
    }

    [Fact(DisplayName = "what hinders a measurement is news the first time it is told and after it has gone away, and not while it stays")]
    public void WhatHindersAMeasurementIsNewsOnce()
    {
        var inHand = new EncodeQualityInHand();

        bool first = inHand.Hinders(EncodeQualityReason.OutputRootNotHeld);
        bool again = inHand.Hinders(EncodeQualityReason.OutputRootNotHeld);
        bool another = inHand.Hinders(EncodeQualityReason.ProgrammeVersionUnread);
        bool gone = inHand.Hinders(null);
        bool back = inHand.Hinders(EncodeQualityReason.ProgrammeVersionUnread);

        Assert.Equal([true, false, true, false, true], [first, again, another, gone, back]);
    }
}
