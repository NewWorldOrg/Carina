using Carina.Domain.DataBroadcast;

namespace Carina.Api.Responder.DataBroadcast;

public sealed record DataBroadcastSettingsResponder(
    string? PostalCode,
    int? Prefecture,
    bool OpensAutomatically,
    bool AllowsCommunication,
    bool HandsTheReceiverId,
    bool AllowsHybridcast,
    bool PlaysSounds,
    DateTime? ChangedAt,
    DateTime? SwitchesChangedAt)
{
    public static DataBroadcastSettingsResponder Of(DataBroadcastSettingsStanding standing)
    {
        ArgumentNullException.ThrowIfNull(standing);

        DataBroadcastSwitches switches = standing.Switches;

        return new DataBroadcastSettingsResponder(
            standing.PostalCode,
            standing.Prefecture,
            switches.OpensAutomatically,
            switches.AllowsCommunication,
            switches.HandsTheReceiverId,
            switches.AllowsHybridcast,
            switches.PlaysSounds,
            standing.ChangedAt,
            standing.SwitchesChangedAt);
    }
}
