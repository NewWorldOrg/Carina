using System.Text.RegularExpressions;

using Carina.Api.Common;
using Carina.Domain.Auth;
using Carina.Domain.Channels;
using Carina.Domain.DataBroadcast;
using Carina.Domain.Driver;

using Puppis.Contracts;

namespace Carina.Api.Services;

public enum DataBroadcastRelayRefusal
{
    NotAllowed = 1,

    NoSuchChannel = 2,

    NoCard = 3,

    DriverUnreachable = 4,

    NoSuchApplication = 5,

    TooManyOutstanding = 6,

    AitNotRead = 7,

    OutsideTheBoundary = 8,
}

public sealed record HybridcastAsk(string Ait, uint OrgId, ushort AppId, string ReceiverScript);

public sealed record HybridcastStart(IssuedPlaybackTicket Ticket, HybridcastApplication Application);

public sealed partial class DataBroadcastRelayService(
    LiveChannelDomainService channels,
    IBroadcasterRelay relay,
    IConditionalAccessCardReader cards,
    IHybridcastRelay hybridcast,
    IHybridcastLaunches launches,
    IPlaybackTicketStore tickets,
    IDataBroadcastSettingsRepository settings)
{
    public const string CommunicationIsOff =
        "Communication for data broadcasts is off in the viewing settings.";

    public const string ReceiverIdIsKept =
        "Handing the receiver's identifier to data broadcasts is off in the viewing settings.";

    public const string NoCardHasAnswered =
        "No conditional-access card has answered the driver, so there is no identifier to hand over.";

    public const string DriverOutOfReach =
        "The driver could not be asked which card answered it.";

    public const string HybridcastIsOff =
        "Hybridcast is off in the viewing settings.";

    public const string NoAitWasRead =
        "The broadcaster's server did not hand over an AIT that could be read.";

    public const string NothingToStart =
        "The AIT names no application to start by these identifiers.";

    public const string TooManyStarted =
        "Too many playback tickets are outstanding to start another application now.";

    public const string NotThisApplication =
        "This ticket started no application on this channel.";

    public const string OutsideTheBoundaryOfTheApplication =
        "The address is outside the boundary of the application.";

    public static PlaybackTarget ApplicationTargetOf(NetworkId network, ServiceId service)
        => PlaybackTarget.HybridcastApplication(ChannelOf(network, service));

    public static bool IsReceiverScriptPath(string? path)
        => path is not null
           && ReceiverScriptPath().IsMatch(path)
           && !path.Contains("//", StringComparison.Ordinal)
           && !path.Contains("..", StringComparison.Ordinal);

    public async Task<ServiceResult<RelayedAit, DataBroadcastRelayRefusal>> ReadAitAsync(
        NetworkId network,
        ServiceId service,
        string uri,
        CancellationToken cancellationToken)
    {
        DataBroadcastLine line = await LineAsync(cancellationToken);

        if (await RefusedAsync(network, service, line.RefusesApplications, cancellationToken) is { } refused)
        {
            return ServiceResult<RelayedAit, DataBroadcastRelayRefusal>.Failure(refused.Said, refused.Refusal);
        }

        RelayedAit read = await hybridcast.ReadAitAsync(ChannelOf(network, service), uri, cancellationToken);

        return ServiceResult<RelayedAit, DataBroadcastRelayRefusal>.Success(read);
    }

    public async Task<ServiceResult<HybridcastStart, DataBroadcastRelayRefusal>> StartApplicationAsync(
        NetworkId network,
        ServiceId service,
        Subject viewer,
        HybridcastAsk ask,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(ask);

        DataBroadcastLine line = await LineAsync(cancellationToken);

        if (await RefusedAsync(network, service, line.RefusesApplications, cancellationToken) is { } refused)
        {
            return ServiceResult<HybridcastStart, DataBroadcastRelayRefusal>.Failure(refused.Said, refused.Refusal);
        }

        string channel = ChannelOf(network, service);
        RelayedAit read = await hybridcast.ReadAitAsync(channel, ask.Ait, cancellationToken);

        if (read.Applications is not { } applications)
        {
            return ServiceResult<HybridcastStart, DataBroadcastRelayRefusal>.Failure(NoAitWasRead, DataBroadcastRelayRefusal.AitNotRead);
        }

        if (applications.FirstOrDefault(application => application.IsStartedBy(ask.OrgId, ask.AppId)) is not { } started)
        {
            return ServiceResult<HybridcastStart, DataBroadcastRelayRefusal>.Failure(NothingToStart, DataBroadcastRelayRefusal.NoSuchApplication);
        }

        if (tickets.Issue(viewer, ApplicationTargetOf(network, service)) is not { } issued)
        {
            return ServiceResult<HybridcastStart, DataBroadcastRelayRefusal>.Failure(TooManyStarted, DataBroadcastRelayRefusal.TooManyOutstanding);
        }

        launches.Keep(issued.InTheClear, new HybridcastLaunch(channel, viewer, started.EntryUrl, started.Reach(), ask.ReceiverScript));

        return ServiceResult<HybridcastStart, DataBroadcastRelayRefusal>.Success(new HybridcastStart(issued, started));
    }

    public ServiceResult<HybridcastLaunch, DataBroadcastRelayRefusal> LaunchFor(NetworkId network, ServiceId service, string? carrier, Subject viewer)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(viewer);

        return launches.Find(carrier) is { } launch && launch.Channel == ChannelOf(network, service) && launch.Subject.Equals(viewer)
            ? ServiceResult<HybridcastLaunch, DataBroadcastRelayRefusal>.Success(launch)
            : ServiceResult<HybridcastLaunch, DataBroadcastRelayRefusal>.Failure(NotThisApplication, DataBroadcastRelayRefusal.NotAllowed);
    }

    public ServiceResult<CancellationToken> EndingOf(string? carrier)
        => ServiceResult<CancellationToken>.Success(launches.EndingOf(carrier));

    public async Task<ServiceResult<RelayedBody, DataBroadcastRelayRefusal>> FetchApplicationAsync(
        HybridcastLaunch launch,
        Uri address,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(address);

        if ((await LineAsync(cancellationToken)).RefusesApplications is { } off)
        {
            return ServiceResult<RelayedBody, DataBroadcastRelayRefusal>.Failure(Said(off), DataBroadcastRelayRefusal.NotAllowed);
        }

        if (!launch.Boundary.Admits(address))
        {
            return ServiceResult<RelayedBody, DataBroadcastRelayRefusal>.Failure(
                OutsideTheBoundaryOfTheApplication,
                DataBroadcastRelayRefusal.OutsideTheBoundary);
        }

        RelayedBody fetched = await hybridcast.FetchAsync(launch.Channel, address, launch.Boundary, cancellationToken);

        return ServiceResult<RelayedBody, DataBroadcastRelayRefusal>.Success(fetched);
    }

    public async Task<ServiceResult<RelayedBody, DataBroadcastRelayRefusal>> PostApplicationAsync(
        HybridcastLaunch launch,
        Uri address,
        PostedBody posted,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(posted);

        if ((await LineAsync(cancellationToken)).RefusesApplications is { } off)
        {
            return ServiceResult<RelayedBody, DataBroadcastRelayRefusal>.Failure(Said(off), DataBroadcastRelayRefusal.NotAllowed);
        }

        if (!launch.Boundary.Admits(address))
        {
            return ServiceResult<RelayedBody, DataBroadcastRelayRefusal>.Failure(
                OutsideTheBoundaryOfTheApplication,
                DataBroadcastRelayRefusal.OutsideTheBoundary);
        }

        RelayedBody answered = await hybridcast.PostAsync(launch.Channel, address, launch.Boundary, posted, cancellationToken);

        return ServiceResult<RelayedBody, DataBroadcastRelayRefusal>.Success(answered);
    }

    public async Task<ServiceResult<RelayedSocket, DataBroadcastRelayRefusal>> OpenApplicationSocketAsync(
        HybridcastLaunch launch,
        Uri address,
        IReadOnlyList<string> subProtocols,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(address);

        if ((await LineAsync(cancellationToken)).RefusesApplications is { } off)
        {
            return ServiceResult<RelayedSocket, DataBroadcastRelayRefusal>.Failure(Said(off), DataBroadcastRelayRefusal.NotAllowed);
        }

        if (!launch.Boundary.Admits(address))
        {
            return ServiceResult<RelayedSocket, DataBroadcastRelayRefusal>.Failure(
                OutsideTheBoundaryOfTheApplication,
                DataBroadcastRelayRefusal.OutsideTheBoundary);
        }

        RelayedSocket opened = await hybridcast.OpenSocketAsync(launch.Channel, address, launch.Boundary, subProtocols, cancellationToken);

        return ServiceResult<RelayedSocket, DataBroadcastRelayRefusal>.Success(opened);
    }

    public async Task<ServiceResult<ConditionalAccessCardDto, DataBroadcastRelayRefusal>> ReceiverIdAsync(
        NetworkId network,
        ServiceId service,
        CancellationToken cancellationToken)
    {
        DataBroadcastLine line = await LineAsync(cancellationToken);

        if (await RefusedAsync(network, service, line.RefusesTheBroadcaster, cancellationToken) is { } refused)
        {
            return ServiceResult<ConditionalAccessCardDto, DataBroadcastRelayRefusal>.Failure(refused.Said, refused.Refusal);
        }

        if (line.RefusesTheReceiverId is { } kept)
        {
            return ServiceResult<ConditionalAccessCardDto, DataBroadcastRelayRefusal>.Failure(
                Said(kept),
                DataBroadcastRelayRefusal.NotAllowed);
        }

        DriverCall<ConditionalAccessCardDto> asked = await cards.GetConditionalAccessCardAsync(cancellationToken);

        if (asked.TryGetValue(out ConditionalAccessCardDto? card))
        {
            return ServiceResult<ConditionalAccessCardDto, DataBroadcastRelayRefusal>.Success(card);
        }

        return asked.Outcome is DriverCallOutcome.Unreachable
            ? ServiceResult<ConditionalAccessCardDto, DataBroadcastRelayRefusal>.Failure(
                DriverOutOfReach,
                DataBroadcastRelayRefusal.DriverUnreachable)
            : ServiceResult<ConditionalAccessCardDto, DataBroadcastRelayRefusal>.Failure(
                NoCardHasAnswered,
                DataBroadcastRelayRefusal.NoCard);
    }

    public async Task<ServiceResult<RelayedText, DataBroadcastRelayRefusal>> TransmitAsync(
        NetworkId network,
        ServiceId service,
        string uri,
        string text,
        string charset,
        CancellationToken cancellationToken)
    {
        DataBroadcastLine line = await LineAsync(cancellationToken);

        if (await RefusedAsync(network, service, line.RefusesTheBroadcaster, cancellationToken) is { } refused)
        {
            return ServiceResult<RelayedText, DataBroadcastRelayRefusal>.Failure(refused.Said, refused.Refusal);
        }

        RelayedText relayed = await relay.TransmitAsync(ChannelOf(network, service), uri, text, charset, cancellationToken);

        return ServiceResult<RelayedText, DataBroadcastRelayRefusal>.Success(relayed);
    }

    public async Task<ServiceResult<RelayedResource, DataBroadcastRelayRefusal>> FetchAsync(
        NetworkId network,
        ServiceId service,
        string uri,
        CancellationToken cancellationToken)
    {
        DataBroadcastLine line = await LineAsync(cancellationToken);

        if (await RefusedAsync(network, service, line.RefusesTheBroadcaster, cancellationToken) is { } refused)
        {
            return ServiceResult<RelayedResource, DataBroadcastRelayRefusal>.Failure(refused.Said, refused.Refusal);
        }

        RelayedResource relayed = await relay.FetchAsync(ChannelOf(network, service), uri, cancellationToken);

        return ServiceResult<RelayedResource, DataBroadcastRelayRefusal>.Success(relayed);
    }

    private static string ChannelOf(NetworkId network, ServiceId service) => $"{network.Value}-{service.Value}";

    private static string Said(DataBroadcastLineRefusal refusal) => refusal switch
    {
        DataBroadcastLineRefusal.CommunicationIsOff => CommunicationIsOff,
        DataBroadcastLineRefusal.HybridcastIsOff => HybridcastIsOff,
        DataBroadcastLineRefusal.ReceiverIdIsKept => ReceiverIdIsKept,
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "A line is refused in one of the ways this type holds."),
    };

    private async Task<DataBroadcastLine> LineAsync(CancellationToken cancellationToken)
        => DataBroadcastSettingsStanding.Over(await settings.ReadAsync(cancellationToken)).Switches.Line;

    private async Task<Refused?> RefusedAsync(
        NetworkId network,
        ServiceId service,
        DataBroadcastLineRefusal? line,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(service);

        if (line is { } refusal)
        {
            return new Refused(Said(refusal), DataBroadcastRelayRefusal.NotAllowed);
        }

        if (await channels.FindAsync(network, service, cancellationToken) is null)
        {
            return new Refused(
                $"No channel {network.Value}-{service.Value} can be watched live here.",
                DataBroadcastRelayRefusal.NoSuchChannel);
        }

        return null;
    }

    [GeneratedRegex("^/[A-Za-z0-9._~/-]{1,255}$")]
    private static partial Regex ReceiverScriptPath();

    private sealed record Refused(string Said, DataBroadcastRelayRefusal Refusal);
}
