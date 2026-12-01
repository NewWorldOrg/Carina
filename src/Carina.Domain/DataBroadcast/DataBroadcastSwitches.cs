namespace Carina.Domain.DataBroadcast;

public sealed record DataBroadcastSwitches(
    bool OpensAutomatically,
    bool AllowsCommunication,
    bool HandsTheReceiverId,
    bool AllowsHybridcast,
    bool PlaysSounds)
{
    public static DataBroadcastSwitches Defaults { get; } = new(
        OpensAutomatically: false,
        AllowsCommunication: false,
        HandsTheReceiverId: false,
        AllowsHybridcast: false,
        PlaysSounds: true);

    public DataBroadcastLine Line => new(AllowsCommunication, AllowsHybridcast, HandsTheReceiverId);

    public DataBroadcastSwitches With(DataBroadcastSwitchesAsked asked)
    {
        ArgumentNullException.ThrowIfNull(asked);

        return new DataBroadcastSwitches(
            asked.OpensAutomatically ?? OpensAutomatically,
            asked.AllowsCommunication ?? AllowsCommunication,
            asked.HandsTheReceiverId ?? HandsTheReceiverId,
            asked.AllowsHybridcast ?? AllowsHybridcast,
            asked.PlaysSounds ?? PlaysSounds);
    }
}

public sealed record DataBroadcastSwitchesAsked(
    bool? OpensAutomatically = null,
    bool? AllowsCommunication = null,
    bool? HandsTheReceiverId = null,
    bool? AllowsHybridcast = null,
    bool? PlaysSounds = null)
{
    public bool NamesNone
        => OpensAutomatically is null
           && AllowsCommunication is null
           && HandsTheReceiverId is null
           && AllowsHybridcast is null
           && PlaysSounds is null;
}
