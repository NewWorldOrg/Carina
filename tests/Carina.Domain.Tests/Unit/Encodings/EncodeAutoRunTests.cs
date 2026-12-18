using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeAutoRunTests
{
    private static readonly DateTime Noon = new(2026, 9, 14, 12, 0, 0, DateTimeKind.Utc);

    private static readonly MachineSettings SixCores = new() { Cores = 6 };

    [Fact(DisplayName = "the auto-run settles on whether it runs and how many cores a run may take")]
    public void TheAutoRunSettlesOnWhetherItRunsAndHowManyCores()
    {
        EncodeAutoRun settled = UnchosenEncodeAutoRun.Settled(false, 3, Noon);

        Assert.Equal(EncodeAutoRun.TheOnlyRow, settled.Id);
        Assert.False(settled.Automatically);
        Assert.Equal(3, settled.MostCores);
        Assert.Equal(Noon, settled.UpdatedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(EncodeAutoRun.MostCoresAnyMachineHas + 1)]
    public void ARunTakesAtLeastOneCoreAndNoMoreThanAnyMachineHas(int cores)
        => Assert.Throws<ArgumentOutOfRangeException>(() => UnchosenEncodeAutoRun.Settled(true, cores, Noon));

    [Fact]
    public void TheRowIsTimedInUtc()
        => Assert.Throws<ArgumentException>(
            () => UnchosenEncodeAutoRun.Settled(true, 2, new DateTime(2026, 9, 14, 12, 0, 0, DateTimeKind.Unspecified)));

    [Fact(DisplayName = "what the auto-run takes is a recording that completed and one cut short, and nothing narrows it")]
    public void WhatTheAutoRunTakesIsWhatEndedWithAFile()
        => Assert.Equal([RecordingOutcome.Complete, RecordingOutcome.Truncated], EncodeAutoRun.Subject);

    [Theory]
    [InlineData(6, 6)]
    [InlineData(EncodeAutoRun.MostCoresAnyMachineHas + 40, EncodeAutoRun.MostCoresAnyMachineHas)]
    [InlineData(0, EncodeAutoRun.FewestCores)]
    [InlineData(-1, EncodeAutoRun.FewestCores)]
    public void TheCapAMachineOffersIsWhatItHasWithinWhatAnyMachineCanHold(int cores, int offered)
        => Assert.Equal(offered, EncodeAutoRun.CoresOn(new MachineSettings { Cores = cores }));

    [Fact(DisplayName = "a machine nobody has settled stands as it was deployed, and says so")]
    public void AMachineNobodyHasSettledStandsAsItWasDeployed()
    {
        EncodeAutoRunStanding standing = EncodeAutoRunStanding.Over(
            null,
            new EncodeSettings { Automatically = false, MostCores = 4 },
            SixCores);

        Assert.False(standing.Automatically);
        Assert.Equal(4, standing.MostCores);
        Assert.False(standing.Stored);
        Assert.Null(standing.UpdatedAt);
    }

    [Fact(DisplayName = "a settled row stands over what the machine was deployed with")]
    public void ASettledRowStandsOverWhatTheMachineWasDeployedWith()
    {
        EncodeAutoRunStanding standing = EncodeAutoRunStanding.Over(
            UnchosenEncodeAutoRun.Settled(true, 1, Noon),
            new EncodeSettings { Automatically = false, MostCores = 4 },
            SixCores);

        Assert.True(standing.Automatically);
        Assert.Equal(1, standing.MostCores);
        Assert.True(standing.Stored);
        Assert.Equal(Noon, standing.UpdatedAt);
    }

    [Fact(DisplayName = "a deployed cap above what this machine has stands as what will actually run")]
    public void ADeployedCapAboveWhatThisMachineHasStandsAsWhatWillRun()
    {
        EncodeAutoRunStanding standing = EncodeAutoRunStanding.Over(
            null,
            new EncodeSettings { MostCores = 8 },
            SixCores);

        Assert.Equal(6, standing.MostCores);
        Assert.False(standing.Stored);
    }

    [Fact(DisplayName = "a settled cap above what this machine has stands as what will actually run")]
    public void ASettledCapAboveWhatThisMachineHasStandsAsWhatWillRun()
    {
        EncodeAutoRunStanding standing = EncodeAutoRunStanding.Over(
            UnchosenEncodeAutoRun.Settled(true, EncodeAutoRun.MostCoresAnyMachineHas, Noon),
            new EncodeSettings { MostCores = 2 },
            SixCores);

        Assert.Equal(6, standing.MostCores);
        Assert.True(standing.Stored);
    }

    [Fact(DisplayName = "a deployed cap of nought is still a core, because a run cannot have none")]
    public void ADeployedCapOfNoughtIsStillACore()
        => Assert.Equal(
            EncodeAutoRun.FewestCores,
            EncodeAutoRunStanding.Over(null, new EncodeSettings { MostCores = 0 }, SixCores).MostCores);

    [Fact(DisplayName = "a machine that says it has no core at all still offers one")]
    public void AMachineThatSaysItHasNoCoreAtAllStillOffersOne()
        => Assert.Equal(
            EncodeAutoRun.FewestCores,
            EncodeAutoRunStanding.Over(null, new EncodeSettings { MostCores = 4 }, new MachineSettings { Cores = 0 }).MostCores);

    [Theory(DisplayName = "the cores a run may take are settled from one up to what this machine has, and no further")]
    [InlineData(1, true)]
    [InlineData(6, true)]
    [InlineData(0, false)]
    [InlineData(7, false)]
    public void TheCoresARunMayTakeAreSettledUpToWhatTheMachineHas(int cores, bool fits)
        => Assert.Equal(fits, EncodeAutoRun.Fits(cores, SixCores));

    [Theory(DisplayName = "a run takes the cores the auto-run allows, or what the machine that runs it has when that is fewer")]
    [InlineData(4, 6, 4)]
    [InlineData(4, 2, 2)]
    public void ARunTakesTheFewerOfTheCapAndTheMachine(int mostCores, int machineCores, int taken)
        => Assert.Equal(
            taken,
            new EncodeAutoRunStanding(true, mostCores, true, Noon).CoresARunTakes(new MachineSettings { Cores = machineCores }));

    [Fact(DisplayName = "the one row keeps the choices of the set, and a row settled without them keeps none")]
    public void TheOneRowKeepsTheChoicesOfTheSet()
    {
        var chosen = new EncodeSetChosen(EncodeCodec.H265, EncodeEncoderChoice.Nvenc, EncodeResolution.Hd, Deinterlace.Leave, new OutputRoot("encodes"));

        Assert.Equal(chosen, EncodeAutoRun.Settled(true, 2, chosen, Noon).Chosen);
        Assert.Equal(new EncodeSetChosen(null, null, null, null, null), UnchosenEncodeAutoRun.Settled(true, 2, Noon).Chosen);
    }

    [Fact(DisplayName = "the one row refuses a choice that is none of those named")]
    public void TheOneRowRefusesAChoiceThatIsNoneOfThoseNamed()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => EncodeAutoRun.Settled(true, 2, new EncodeSetChosen(null, (EncodeEncoderChoice)99, null, null, null), Noon));

    [Fact(DisplayName = "a machine nobody chose an encoder for leaves it to the machine, and one that was chosen for says which")]
    public void TheStandingSaysWhichEncoderWasChosen()
    {
        var chosen = new EncodeSetChosen(null, EncodeEncoderChoice.Software, null, null, null);

        Assert.Equal(EncodeEncoderChoice.Auto, EncodeAutoRunStanding.Over(null, new EncodeSettings(), SixCores).Encoder);
        Assert.Equal(
            EncodeEncoderChoice.Auto,
            EncodeAutoRunStanding.Over(UnchosenEncodeAutoRun.Settled(true, 2, Noon), new EncodeSettings(), SixCores).Encoder);
        Assert.Equal(
            EncodeEncoderChoice.Software,
            EncodeAutoRunStanding.Over(EncodeAutoRun.Settled(true, 2, chosen, Noon), new EncodeSettings(), SixCores).Encoder);
    }

    [Theory]
    [InlineData(EncodeEncoderChoice.Auto, EncodeEncoder.Vaapi, CardKind.Vaapi, EncodeEncoder.Vaapi)]
    [InlineData(EncodeEncoderChoice.Auto, EncodeEncoder.Software, CardKind.Nvenc, EncodeEncoder.Software)]
    [InlineData(EncodeEncoderChoice.Software, EncodeEncoder.Nvenc, CardKind.Nvenc, EncodeEncoder.Software)]
    [InlineData(EncodeEncoderChoice.Nvenc, EncodeEncoder.Software, CardKind.Nvenc, EncodeEncoder.Nvenc)]
    [InlineData(EncodeEncoderChoice.Vaapi, EncodeEncoder.Software, CardKind.Vaapi, EncodeEncoder.Vaapi)]
    [InlineData(EncodeEncoderChoice.Vaapi, EncodeEncoder.Software, CardKind.Nvenc, EncodeEncoder.Software)]
    public void ARunAsksForTheChosenEncoderAndForTheDeployedOneWhenLeftToTheMachine(
        EncodeEncoderChoice chosen,
        EncodeEncoder deployed,
        CardKind card,
        EncodeEncoder asked)
        => Assert.Equal(
            asked,
            new EncodeAutoRunStanding(true, 2, true, Noon) { Encoder = chosen }.Asks(deployed, new MachineSettings { Card = card }));
}
