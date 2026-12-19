using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeSetsTests
{
    private static readonly DateTime Noon = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

    private static readonly OutputRoot Encodes = new("encodes");

    private static readonly OutputRoot Elsewhere = new("elsewhere");

    private static readonly MachineCapabilities WithACard = MachineCapabilities.Of(
        CardStanding.Usable,
        [Faculty.EncodeH264OnTheProcessor, Faculty.EncodeH264OnTheCard, Faculty.EncodeH265OnTheCard],
        string.Empty);

    private static readonly MachineCapabilities ProcessorOnly = MachineCapabilities.Of(
        CardStanding.NodeMissing,
        [Faculty.EncodeH264OnTheProcessor],
        string.Empty);

    private static readonly EncodeSetGround Ground = new(WithACard, CardKind.Nvenc, [Encodes, Elsewhere]);

    [Fact(DisplayName = "a machine nobody has chosen for and that holds no row stands on the defaults and the first root it holds")]
    public void AMachineNobodyHasChosenForStandsOnTheDefaults()
    {
        EncodeSet set = EncodeSets.Resolved(null, EncodeSets.Pointed([], []), Ground);

        Assert.Equal(new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, Encodes), set);
    }

    [Fact(DisplayName = "a machine that cannot make H.265 defaults to H.264, and one that holds no root has nowhere")]
    public void AMachineThatCannotMakeH265DefaultsToH264()
    {
        EncodeSet set = EncodeSets.Resolved(null, EncodeSets.Pointed([], []), new EncodeSetGround(ProcessorOnly, CardKind.Vaapi, []));

        Assert.Equal(EncodeCodec.H264, set.Codec);
        Assert.Null(set.OutputRoot);
    }

    [Fact(DisplayName = "what nobody chose is read from the newest destination still offered and the profile it encodes with")]
    public void WhatNobodyChoseIsReadFromTheNewestDestinationStillOffered()
    {
        EncodeProfile older = Profile(EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField, Noon.AddDays(-3));
        EncodeProfile newer = Profile(EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.EveryFrame, Noon.AddDays(-2));
        EncodeDestination first = Destination(Encodes, older.Id, Noon.AddDays(-3));
        EncodeDestination second = Destination(Elsewhere, newer.Id, Noon.AddDays(-2));
        EncodeDestination gone = Destination(Encodes, older.Id, Noon.AddDays(-1));
        gone.Retire(Noon);

        EncodeSetPointer pointed = EncodeSets.Pointed([first, second, gone], [older, newer]);
        EncodeSet set = EncodeSets.Resolved(null, pointed, Ground);

        Assert.Same(second, pointed.Destination);
        Assert.Same(newer, pointed.Profile);
        Assert.Equal(new EncodeSet(EncodeCodec.H264, EncodeEncoderChoice.Auto, EncodeResolution.Hd, Deinterlace.EveryFrame, Elsewhere), set);
    }

    [Fact(DisplayName = "what was chosen stands over what the rows say, one choice at a time")]
    public void WhatWasChosenStandsOverWhatTheRowsSay()
    {
        EncodeProfile profile = Profile(EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.EveryFrame, Noon.AddDays(-2));
        EncodeDestination destination = Destination(Elsewhere, profile.Id, Noon.AddDays(-2));
        var chosen = new EncodeSetChosen(EncodeCodec.H265, EncodeEncoderChoice.Nvenc, null, null, Encodes);

        EncodeSet set = EncodeSets.Resolved(chosen, EncodeSets.Pointed([destination], [profile]), Ground);

        Assert.Equal(new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Nvenc, EncodeResolution.Hd, Deinterlace.EveryFrame, Encodes), set);
    }

    [Fact(DisplayName = "the rates in use are the pointed profile's, and the defaults where no profile stands")]
    public void TheRatesInUseAreThePointedProfiles()
    {
        EncodeProfile profile = Profile(EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.EveryFrame, Noon.AddDays(-2), 23, 27);
        EncodeDestination destination = Destination(Encodes, profile.Id, Noon.AddDays(-2));

        EncodeRate carried = EncodeSets.Rate(EncodeSets.Pointed([destination], [profile]));
        EncodeRate unmeasured = EncodeSets.Rate(EncodeSets.Pointed([], []));

        Assert.Equal((23, 27), (carried.RateFactor.RateFactor, carried.Quantiser.Quantiser));
        Assert.Equal(
            (EncodeProfileDefaults.RateFactor, EncodeProfileDefaults.Quantiser),
            (unmeasured.RateFactor.RateFactor, unmeasured.Quantiser.Quantiser));
    }

    [Fact(DisplayName = "rows that already say what the set says are kept, and nothing is written")]
    public void RowsThatAlreadyAgreeAreKept()
    {
        EncodeProfile profile = Profile(EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField, Noon.AddDays(-2));
        EncodeDestination destination = Destination(Encodes, profile.Id, Noon.AddDays(-2));
        var set = new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, Encodes);

        EncodeSetAgreement agreed = Assert.IsType<EncodeSetAgreement>(EncodeSets.Agreed(set, Ground.Held, [destination], [profile], Noon));

        Assert.Same(profile, agreed.Rows.Profile);
        Assert.Same(destination, agreed.Rows.Destination);
        Assert.False(agreed.Writes);
    }

    [Fact(DisplayName = "a changed codec writes a new profile with the rates of the one before, a destination that names it, and retires both rows before")]
    public void AChangedCodecWritesANewProfileAndRetiresTheRowsBefore()
    {
        EncodeProfile profile = Profile(EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.EveryField, Noon.AddDays(-2), 23, 27);
        EncodeDestination destination = Destination(Encodes, profile.Id, Noon.AddDays(-2));
        var set = new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, Encodes);

        EncodeSetAgreement agreed = Assert.IsType<EncodeSetAgreement>(EncodeSets.Agreed(set, Ground.Held, [destination], [profile], Noon));

        Assert.Same(agreed.Rows.Profile, agreed.NewProfile);
        Assert.Same(agreed.Rows.Destination, agreed.NewDestination);
        Assert.NotEqual(profile.Id, agreed.Rows.Profile.Id);
        Assert.Equal(EncodeCodec.H265, agreed.Rows.Profile.Codec);
        Assert.Equal((23, 27), (agreed.Rows.Profile.SoftwareRateControl.RateFactor, agreed.Rows.Profile.VaapiRateControl.Quantiser));
        Assert.Equal(Noon, agreed.Rows.Profile.DefinedAt);
        Assert.Equal(agreed.Rows.Profile.Id, agreed.Rows.Destination.DefaultProfileId);
        Assert.Equal(Encodes, agreed.Rows.Destination.OutputRoot);
        Assert.Equal([profile], agreed.ProfilesRetired);
        Assert.Equal([destination], agreed.DestinationsRetired);
        Assert.Equal(Noon, profile.RetiredAt);
        Assert.Equal(Noon, destination.RetiredAt);
    }

    [Fact(DisplayName = "a changed output root keeps the profile and writes a destination only")]
    public void AChangedOutputRootKeepsTheProfile()
    {
        EncodeProfile profile = Profile(EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField, Noon.AddDays(-2));
        EncodeDestination destination = Destination(Encodes, profile.Id, Noon.AddDays(-2));
        var set = new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, Elsewhere);

        EncodeSetAgreement agreed = Assert.IsType<EncodeSetAgreement>(EncodeSets.Agreed(set, Ground.Held, [destination], [profile], Noon));

        Assert.Same(profile, agreed.Rows.Profile);
        Assert.Null(agreed.NewProfile);
        Assert.Equal(Elsewhere, Assert.IsType<EncodeDestination>(agreed.NewDestination).OutputRoot);
        Assert.Empty(agreed.ProfilesRetired);
        Assert.Equal([destination], agreed.DestinationsRetired);
        Assert.False(profile.IsRetired);
    }

    [Fact(DisplayName = "a machine with no row gets a profile on the default rates and a destination")]
    public void AMachineWithNoRowGetsBoth()
    {
        var set = new EncodeSet(EncodeCodec.H264, EncodeEncoderChoice.Auto, EncodeResolution.FullHd, Deinterlace.Leave, Encodes);

        EncodeSetAgreement agreed = Assert.IsType<EncodeSetAgreement>(EncodeSets.Agreed(set, Ground.Held, [], [], Noon));

        Assert.True(agreed.Writes);
        Assert.Equal(EncodeResolution.FullHd, agreed.Rows.Profile.Resolution);
        Assert.Equal(Deinterlace.Leave, agreed.Rows.Profile.Deinterlace);
        Assert.Equal(EncodeProfileDefaults.RateFactor, agreed.Rows.Profile.SoftwareRateControl.RateFactor);
        Assert.Equal(EncodeProfileDefaults.Quantiser, agreed.Rows.Profile.VaapiRateControl.Quantiser);
    }

    [Fact(DisplayName = "every other destination and profile still offered is retired, so one of each is left")]
    public void EveryOtherRowStillOfferedIsRetired()
    {
        EncodeProfile kept = Profile(EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField, Noon.AddDays(-2));
        EncodeProfile spare = Profile(EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.Leave, Noon.AddDays(-5));
        EncodeDestination older = Destination(Elsewhere, spare.Id, Noon.AddDays(-5));
        EncodeDestination newest = Destination(Encodes, kept.Id, Noon.AddDays(-2));
        var set = new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, Encodes);

        EncodeSetAgreement agreed = Assert.IsType<EncodeSetAgreement>(EncodeSets.Agreed(set, Ground.Held, [older, newest], [spare, kept], Noon));

        Assert.Same(kept, agreed.Rows.Profile);
        Assert.Same(newest, agreed.Rows.Destination);
        Assert.Equal([spare], agreed.ProfilesRetired);
        Assert.Equal([older], agreed.DestinationsRetired);
        Assert.True(agreed.Writes);
    }

    [Fact(DisplayName = "BR-ED2-015: a profile that was retired is not taken up again: a set that says the same gets a new row")]
    public void ARetiredProfileIsNotTakenUpAgain()
    {
        EncodeProfile retired = Profile(EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField, Noon.AddDays(-2));
        EncodeDestination destination = Destination(Encodes, retired.Id, Noon.AddDays(-2));
        retired.Retire(Noon.AddDays(-1));
        var set = new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, Encodes);

        EncodeSetAgreement agreed = Assert.IsType<EncodeSetAgreement>(EncodeSets.Agreed(set, Ground.Held, [destination], [retired], Noon));

        Assert.NotEqual(retired.Id, agreed.Rows.Profile.Id);
        Assert.Empty(agreed.ProfilesRetired);
        Assert.Equal([destination], agreed.DestinationsRetired);
    }

    [Fact(DisplayName = "a set with nowhere to put an artefact agrees with no rows, and none is written")]
    public void ASetWithNowhereAgreesWithNoRows()
    {
        var set = new EncodeSet(EncodeCodec.H264, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, null);

        Assert.Null(EncodeSets.Agreed(set, Ground.Held, [], [], Noon));
    }

    [Fact(DisplayName = "a set whose root this process does not hold agrees with no rows, and the rows that stand are neither kept nor retired")]
    public void ASetWhoseRootIsNotHeldAgreesWithNoRows()
    {
        EncodeProfile profile = Profile(EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.EveryFrame, Noon.AddDays(-2));
        EncodeDestination destination = Destination(new OutputRoot("gone"), profile.Id, Noon.AddDays(-1));
        EncodeSet set = EncodeSets.Resolved(null, EncodeSets.Pointed([destination], [profile]), Ground);

        Assert.Equal(new OutputRoot("gone"), set.OutputRoot);
        Assert.False(set.GoesInto(Ground.Held));
        Assert.Null(EncodeSets.Agreed(set, Ground.Held, [destination], [profile], Noon));
        Assert.False(destination.IsRetired);
        Assert.False(profile.IsRetired);
    }

    [Fact(DisplayName = "where artefacts go is settled when the set's root is one this process holds, and nothing is defined when it has none or holds another")]
    public void WhereArtefactsGoFollowsWhetherTheRootIsHeld()
    {
        EncodeSetOffer offer = EncodeSetOffer.On(Ground);
        EncodeRate rate = EncodeSets.Rate(EncodeSets.Pointed([], []));
        EncodeSet held = EncodeSets.Resolved(null, EncodeSets.Pointed([], []), Ground);

        Assert.Equal(EncodeUnaskedStanding.Settled, new EncodeSetStanding(held, rate, offer).WhereArtefactsGo);
        Assert.Equal(
            EncodeUnaskedStanding.NothingIsDefined,
            new EncodeSetStanding(held with { OutputRoot = new OutputRoot("gone") }, rate, offer).WhereArtefactsGo);
        Assert.Equal(
            EncodeUnaskedStanding.NothingIsDefined,
            new EncodeSetStanding(held with { OutputRoot = null }, rate, offer).WhereArtefactsGo);
    }

    [Theory(DisplayName = "the encoder a set really runs on is the one chosen, the card when left to a machine deployed for it, and the processor where the card cannot make the codec")]
    [InlineData(EncodeEncoderChoice.Auto, EncodeEncoder.Nvenc, EncodeCodec.H265, EncodeEncoder.Nvenc)]
    [InlineData(EncodeEncoderChoice.Auto, EncodeEncoder.Software, EncodeCodec.H264, EncodeEncoder.Software)]
    [InlineData(EncodeEncoderChoice.Auto, EncodeEncoder.Software, EncodeCodec.H265, EncodeEncoder.Nvenc)]
    [InlineData(EncodeEncoderChoice.Software, EncodeEncoder.Nvenc, EncodeCodec.H264, EncodeEncoder.Software)]
    [InlineData(EncodeEncoderChoice.Nvenc, EncodeEncoder.Software, EncodeCodec.H264, EncodeEncoder.Nvenc)]
    [InlineData(EncodeEncoderChoice.Vaapi, EncodeEncoder.Nvenc, EncodeCodec.H265, EncodeEncoder.Nvenc)]
    public void TheEncoderASetReallyRunsOn(EncodeEncoderChoice chosen, EncodeEncoder deployed, EncodeCodec codec, EncodeEncoder runs)
    {
        var set = new EncodeSet(codec, chosen, EncodeResolution.AsSource, Deinterlace.EveryField, Encodes);

        Assert.Equal(runs, EncodeSets.Encoder(set, Ground with { Prefer = deployed }));
    }

    [Fact(DisplayName = "a set nothing on the machine can encode runs on no encoder and is no case to measure")]
    public void ASetNothingCanEncodeIsNoCase()
    {
        var set = new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, Encodes);
        var ground = new EncodeSetGround(ProcessorOnly, CardKind.Vaapi, [Encodes]);

        Assert.Null(EncodeSets.Encoder(set, ground));
        Assert.Null(EncodeSets.Measured(set, ground));
    }

    [Fact(DisplayName = "the case a set is measured as is the programme's version, the encoder it runs on, and its codec, size and fields")]
    public void TheCaseASetIsMeasuredAs()
    {
        var set = new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.Hd, Deinterlace.EveryFrame, Encodes);

        EncodeQualityCase? measured = EncodeSets.Measured(set, Ground with { Prefer = EncodeEncoder.Nvenc, FfmpegVersion = "6.1" });

        Assert.Equal(new EncodeQualityCase("6.1", EncodeEncoder.Nvenc, EncodeCodec.H265, EncodeResolution.Hd, Deinterlace.EveryFrame), measured);
    }

    [Fact(DisplayName = "a ground nobody read a version for measures under the name of a version unread")]
    public void AGroundWithNoVersionMeasuresAsUnread()
        => Assert.Equal(EncodeQualityCase.VersionUnread, Ground.FfmpegVersion);

    [Fact(DisplayName = "a measured value that differs from the standing profile's writes a new profile with it, keeps the destination's root, and retires the rows before")]
    public void AMeasuredValueThatDiffersWritesANewProfile()
    {
        EncodeProfile profile = Profile(EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField, Noon.AddDays(-2), 21, 26);
        EncodeDestination destination = Destination(Encodes, profile.Id, Noon.AddDays(-2));
        var set = new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, Encodes);

        EncodeSetAgreement agreed = Assert.IsType<EncodeSetAgreement>(EncodeSets.Agreed(set, Ground.Held, [destination], [profile], Noon, 23));

        Assert.Same(agreed.Rows.Profile, agreed.NewProfile);
        Assert.Equal((21, 23), (agreed.Rows.Profile.SoftwareRateControl.RateFactor, agreed.Rows.Profile.VaapiRateControl.Quantiser));
        Assert.Equal(agreed.Rows.Profile.Id, Assert.IsType<EncodeDestination>(agreed.NewDestination).DefaultProfileId);
        Assert.Equal(Encodes, agreed.Rows.Destination.OutputRoot);
        Assert.Equal([profile], agreed.ProfilesRetired);
        Assert.Equal([destination], agreed.DestinationsRetired);
    }

    [Fact(DisplayName = "a measured value the standing profile already has writes nothing")]
    public void AMeasuredValueTheProfileAlreadyHasWritesNothing()
    {
        EncodeProfile profile = Profile(EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField, Noon.AddDays(-2), 20, 23);
        EncodeDestination destination = Destination(Encodes, profile.Id, Noon.AddDays(-2));
        var set = new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, Encodes);

        EncodeSetAgreement agreed = Assert.IsType<EncodeSetAgreement>(EncodeSets.Agreed(set, Ground.Held, [destination], [profile], Noon, 23));

        Assert.Same(profile, agreed.Rows.Profile);
        Assert.False(agreed.Writes);
    }

    [Fact(DisplayName = "a machine with no rows yet writes its first profile at the measured value")]
    public void AMachineWithNoRowsWritesItsFirstProfileAtTheMeasuredValue()
    {
        var set = new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, Encodes);

        EncodeSetAgreement agreed = Assert.IsType<EncodeSetAgreement>(EncodeSets.Agreed(set, Ground.Held, [], [], Noon, 22));

        Assert.Equal(
            (EncodeProfileDefaults.RateFactor, 22),
            (agreed.Rows.Profile.SoftwareRateControl.RateFactor, agreed.Rows.Profile.VaapiRateControl.Quantiser));
    }

    private static EncodeProfile Profile(
        EncodeCodec codec,
        EncodeResolution resolution,
        Deinterlace deinterlace,
        DateTime at,
        int rateFactor = 20,
        int quantiser = 26)
        => EncodeProfile.Define(
            EncodeProfileId.New(),
            new EncodeLabel("Viewing"),
            codec,
            resolution,
            deinterlace,
            new ConstantRateFactor(rateFactor),
            new ConstantQuantiser(quantiser),
            at);

    private static EncodeDestination Destination(OutputRoot root, EncodeProfileId profile, DateTime at)
        => EncodeDestination.Define(EncodeDestinationId.New(), new EncodeLabel("Shelf"), root, profile, at);
}
