using Carina.Domain.DataBroadcast;

namespace Carina.Domain.Tests.Unit.DataBroadcast;

[Trait("Category", "Unit")]
public sealed class DataBroadcastSwitchesTests
{
    [Fact(DisplayName = "BR-BD-016: by default the data broadcast neither opens by itself, communicates, hands the receiver's identifier over nor runs Hybridcast, and plays its sounds")]
    public void TheDefaultsAreEverythingOffButTheSounds()
    {
        DataBroadcastSwitches defaults = DataBroadcastSwitches.Defaults;

        Assert.Equal(
            (false, false, false, false, true),
            (defaults.OpensAutomatically, defaults.AllowsCommunication, defaults.HandsTheReceiverId, defaults.AllowsHybridcast, defaults.PlaysSounds));
    }

    [Theory(DisplayName = "BR-BD-011: the line the relays decide by is the communication, Hybridcast and the receiver's identifier as switched")]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void TheLineIsWhatTheSwitchesSay(bool communication, bool hybridcast, bool receiverId)
    {
        DataBroadcastSwitches switches = DataBroadcastSwitches.Defaults with
        {
            AllowsCommunication = communication,
            AllowsHybridcast = hybridcast,
            HandsTheReceiverId = receiverId,
        };

        Assert.Equal(new DataBroadcastLine(communication, hybridcast, receiverId), switches.Line);
    }

    [Fact(DisplayName = "BR-BD-016: opening by itself and the sounds have no say in the line")]
    public void OpeningAndSoundsHaveNoSayInTheLine()
    {
        DataBroadcastSwitches switches = DataBroadcastSwitches.Defaults with { OpensAutomatically = true, PlaysSounds = false };

        Assert.Equal(DataBroadcastSwitches.Defaults.Line, switches.Line);
    }

    [Fact(DisplayName = "BR-BD-016: a switch asked for moves, and every switch not asked for stays as it stands")]
    public void ASwitchAskedForMovesAndTheRestStay()
    {
        DataBroadcastSwitches standing = new(true, true, false, true, false);

        DataBroadcastSwitches moved = standing.With(new DataBroadcastSwitchesAsked(HandsTheReceiverId: true, AllowsHybridcast: false));

        Assert.Equal(new DataBroadcastSwitches(true, true, true, false, false), moved);
    }

    [Fact(DisplayName = "BR-BD-016: every switch can be asked for at once")]
    public void EverySwitchCanBeAskedForAtOnce()
    {
        DataBroadcastSwitches moved = DataBroadcastSwitches.Defaults.With(new DataBroadcastSwitchesAsked(true, true, true, true, false));

        Assert.Equal(new DataBroadcastSwitches(true, true, true, true, false), moved);
    }

    [Fact(DisplayName = "BR-BD-016: asking for no switch is told apart from asking for one")]
    public void AskingForNoSwitchIsToldApart()
    {
        Assert.True(new DataBroadcastSwitchesAsked().NamesNone);
        Assert.False(new DataBroadcastSwitchesAsked(OpensAutomatically: false).NamesNone);
        Assert.False(new DataBroadcastSwitchesAsked(AllowsCommunication: true).NamesNone);
        Assert.False(new DataBroadcastSwitchesAsked(HandsTheReceiverId: false).NamesNone);
        Assert.False(new DataBroadcastSwitchesAsked(AllowsHybridcast: false).NamesNone);
        Assert.False(new DataBroadcastSwitchesAsked(PlaysSounds: true).NamesNone);
    }
}
