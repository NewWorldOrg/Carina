using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeSetDomainServiceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Noon = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

    private static readonly OutputRoot Encodes = new("encodes");

    private static readonly OutputRoot Elsewhere = new("elsewhere");

    private static readonly EncodeSetGround Ground = new(
        MachineCapabilities.Of(
            CardStanding.Usable,
            [Faculty.EncodeH264OnTheProcessor, Faculty.EncodeH264OnTheCard, Faculty.EncodeH265OnTheCard],
            string.Empty),
        CardKind.Nvenc,
        [Encodes, Elsewhere]);

    private static readonly EncodeSetDraft Untouched = new(null, null, null, null, null);

    private readonly HeldEncodeAutoRun rows = new();

    private readonly HeldEncodeProfiles profiles = new();

    private readonly HeldEncodeDestinations destinations = new();

    private EncodeSetDomainService Service => new(rows, profiles, destinations, new UnguardedWrites());

    [Fact(DisplayName = "reading says what stands and writes nothing")]
    public async Task ReadingSaysWhatStandsAndWritesNothing()
    {
        EncodeSetStanding standing = await Service.ReadAsync(Ground, Cancel);

        Assert.Equal(new EncodeSet(EncodeCodec.H265, EncodeEncoderChoice.Auto, EncodeResolution.AsSource, Deinterlace.EveryField, Encodes), standing.Set);
        Assert.Equal(EncodeProfileDefaults.RateFactor, standing.Rate.RateFactor.RateFactor);
        Assert.Equal(EncodeProfileDefaults.Quantiser, standing.Rate.Quantiser.Quantiser);
        Assert.Empty(profiles.Profiles);
        Assert.Empty(destinations.Destinations);
        Assert.Equal(0, rows.Saves);
    }

    [Fact(DisplayName = "settling keeps the choices in the one row and writes the profile and the destination that say the same, inside one turn")]
    public async Task SettlingKeepsTheChoicesAndWritesTheRows()
    {
        EncodeSetSettling settled = await Service.SettleAsync(
            new EncodeSetAsked(false, 3, new EncodeSetDraft(EncodeCodec.H264, EncodeEncoderChoice.Software, EncodeResolution.Hd, Deinterlace.Leave, "elsewhere")),
            Ground,
            Noon,
            Cancel);

        EncodeAutoRun kept = Assert.IsType<EncodeAutoRun>(await rows.ReadAsync(Cancel));
        EncodeProfile profile = Assert.Single(profiles.Profiles);
        EncodeDestination destination = Assert.Single(destinations.Destinations);

        Assert.Empty(settled.Refusals);
        Assert.Equal(1, rows.Turns);
        Assert.False(kept.Automatically);
        Assert.Equal(3, kept.MostCores);
        Assert.Equal(
            new EncodeSetChosen(EncodeCodec.H264, EncodeEncoderChoice.Software, EncodeResolution.Hd, Deinterlace.Leave, Elsewhere),
            kept.Chosen);
        Assert.Equal((EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.Leave), (profile.Codec, profile.Resolution, profile.Deinterlace));
        Assert.Equal(Elsewhere, destination.OutputRoot);
        Assert.Equal(profile.Id, destination.DefaultProfileId);
        Assert.Equal(kept.Chosen, Assert.IsType<EncodeSetStanding>(settled.Standing).Set.AsChosen);
    }

    [Fact(DisplayName = "a choice left out stands as it stood")]
    public async Task AChoiceLeftOutStandsAsItStood()
    {
        await Service.SettleAsync(
            new EncodeSetAsked(true, 2, new EncodeSetDraft(EncodeCodec.H264, EncodeEncoderChoice.Nvenc, EncodeResolution.Hd, Deinterlace.Leave, "elsewhere")),
            Ground,
            Noon,
            Cancel);

        EncodeSetSettling settled = await Service.SettleAsync(new EncodeSetAsked(false, 1, Untouched), Ground, Noon.AddMinutes(1), Cancel);

        Assert.Equal(
            new EncodeSet(EncodeCodec.H264, EncodeEncoderChoice.Nvenc, EncodeResolution.Hd, Deinterlace.Leave, Elsewhere),
            Assert.IsType<EncodeSetStanding>(settled.Standing).Set);
        Assert.Single(profiles.Profiles);
        Assert.Single(destinations.Destinations);
    }

    [Fact(DisplayName = "changing the codec writes a new profile and a destination that names it, and retires the rows before")]
    public async Task ChangingTheCodecWritesANewProfileAndRetiresTheRowsBefore()
    {
        await Service.SettleAsync(new EncodeSetAsked(true, 2, Untouched), Ground, Noon, Cancel);
        EncodeProfile before = Assert.Single(profiles.Profiles);
        EncodeDestination placedBefore = Assert.Single(destinations.Destinations);

        await Service.SettleAsync(
            new EncodeSetAsked(true, 2, Untouched with { Codec = EncodeCodec.H264 }),
            Ground,
            Noon.AddMinutes(1),
            Cancel);

        Assert.Equal(Noon.AddMinutes(1), before.RetiredAt);
        Assert.Equal(Noon.AddMinutes(1), placedBefore.RetiredAt);
        EncodeProfile after = Assert.Single(profiles.Profiles, profile => !profile.IsRetired);
        EncodeDestination placedAfter = Assert.Single(destinations.Destinations, destination => !destination.IsRetired);
        Assert.Equal(EncodeCodec.H264, after.Codec);
        Assert.Equal(after.Id, placedAfter.DefaultProfileId);
    }

    [Fact(DisplayName = "changing only the encoder writes no row beside the one that keeps the choices")]
    public async Task ChangingOnlyTheEncoderWritesNoOtherRow()
    {
        await Service.SettleAsync(new EncodeSetAsked(true, 2, Untouched), Ground, Noon, Cancel);

        EncodeSetSettling settled = await Service.SettleAsync(
            new EncodeSetAsked(true, 2, Untouched with { Encoder = EncodeEncoderChoice.Nvenc }),
            Ground,
            Noon.AddMinutes(1),
            Cancel);

        Assert.False(Assert.IsType<EncodeSetAgreement>(settled.Agreement).Writes);
        Assert.Single(profiles.Profiles);
        Assert.Single(destinations.Destinations);
        Assert.Equal(EncodeEncoderChoice.Nvenc, (await rows.ReadAsync(Cancel))!.Encoder);
    }

    [Fact(DisplayName = "a refused choice keeps nothing: neither the one row nor a profile nor a destination is written")]
    public async Task ARefusedChoiceKeepsNothing()
    {
        EncodeSetSettling settled = await Service.SettleAsync(
            new EncodeSetAsked(false, 1, Untouched with { OutputRoot = "nowhere" }),
            Ground,
            Noon,
            Cancel);

        Assert.Equal([EncodeSetRefusal.OutputRootNotOffered], settled.Refusals);
        Assert.Null(settled.Standing);
        Assert.Equal(0, rows.Saves);
        Assert.Empty(profiles.Profiles);
        Assert.Empty(destinations.Destinations);
    }

    [Fact(DisplayName = "agreeing on a machine nobody settled writes the rows the defaults say and leaves the one row unwritten")]
    public async Task AgreeingOnAMachineNobodySettledWritesTheRowsTheDefaultsSay()
    {
        EncodeSetAgreement agreement = Assert.IsType<EncodeSetAgreement>(await Service.AgreeAsync(Ground, Noon, Cancel));

        Assert.Equal(EncodeCodec.H265, agreement.Rows.Profile.Codec);
        Assert.Equal(Encodes, agreement.Rows.Destination.OutputRoot);
        Assert.Same(agreement.Rows.Profile, Assert.Single(profiles.Profiles));
        Assert.Same(agreement.Rows.Destination, Assert.Single(destinations.Destinations));
        Assert.Equal(0, rows.Saves);
        Assert.Equal(1, rows.Turns);
    }

    [Fact(DisplayName = "agreeing twice writes once")]
    public async Task AgreeingTwiceWritesOnce()
    {
        EncodeSetAgreement first = Assert.IsType<EncodeSetAgreement>(await Service.AgreeAsync(Ground, Noon, Cancel));
        EncodeSetAgreement second = Assert.IsType<EncodeSetAgreement>(await Service.AgreeAsync(Ground, Noon.AddMinutes(1), Cancel));

        Assert.True(first.Writes);
        Assert.False(second.Writes);
        Assert.Same(first.Rows.Profile, second.Rows.Profile);
        Assert.Same(first.Rows.Destination, second.Rows.Destination);
    }

    [Fact(DisplayName = "a machine that holds no root agrees on no rows and writes none")]
    public async Task AMachineThatHoldsNoRootAgreesOnNoRows()
    {
        Assert.Null(await Service.AgreeAsync(Ground with { Held = [] }, Noon, Cancel));
        Assert.Empty(profiles.Profiles);
        Assert.Empty(destinations.Destinations);
    }

    [Fact(DisplayName = "rows that name a root this process no longer holds are agreed on by nobody: nothing is written and nothing is retired")]
    public async Task RowsThatNameARootNoLongerHeldAreNotAgreedOn()
    {
        await Service.AgreeAsync(Ground, Noon, Cancel);

        EncodeSetGround moved = Ground with { Held = [Elsewhere] };

        Assert.Null(await Service.AgreeAsync(moved, Noon.AddHours(1), Cancel));
        Assert.Equal(EncodeUnaskedStanding.NothingIsDefined, (await Service.ReadAsync(moved, Cancel)).WhereArtefactsGo);
        Assert.Equal(Encodes, Assert.Single(destinations.Destinations).OutputRoot);
        Assert.False(Assert.Single(destinations.Destinations).IsRetired);
        Assert.False(Assert.Single(profiles.Profiles).IsRetired);
    }

    [Fact(DisplayName = "settling without naming a root, while the rows name one no longer held, keeps the choices and writes no destination for that root")]
    public async Task SettlingWithoutARootWhileTheRowsNameOneNoLongerHeldWritesNoDestination()
    {
        await Service.AgreeAsync(Ground, Noon, Cancel);

        EncodeSetSettling settled = await Service.SettleAsync(
            new EncodeSetAsked(true, 2, Untouched with { Resolution = EncodeResolution.Hd }),
            Ground with { Held = [Elsewhere] },
            Noon.AddHours(1),
            Cancel);

        Assert.Empty(settled.Refusals);
        Assert.Null(settled.Agreement);
        Assert.Equal(EncodeResolution.Hd, Assert.IsType<EncodeAutoRun>(await rows.ReadAsync(Cancel)).Resolution);
        Assert.Equal(EncodeUnaskedStanding.NothingIsDefined, Assert.IsType<EncodeSetStanding>(settled.Standing).WhereArtefactsGo);
        Assert.Single(destinations.Destinations);
        Assert.Single(profiles.Profiles);
    }

    [Fact(DisplayName = "choosing a root that is held, after the rows named one no longer held, writes its destination and retires the one before")]
    public async Task ChoosingAHeldRootAfterOneNoLongerHeldWritesItsDestination()
    {
        await Service.AgreeAsync(Ground, Noon, Cancel);

        EncodeSetSettling settled = await Service.SettleAsync(
            new EncodeSetAsked(true, 2, Untouched with { OutputRoot = "elsewhere" }),
            Ground with { Held = [Elsewhere] },
            Noon.AddHours(1),
            Cancel);

        Assert.Equal(Elsewhere, Assert.IsType<EncodeSetAgreement>(settled.Agreement).Rows.Destination.OutputRoot);
        Assert.Equal(Elsewhere, Assert.Single(destinations.Destinations, each => !each.IsRetired).OutputRoot);
    }
}
