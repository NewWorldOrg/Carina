using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Infrastructure.Configuration;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Puppis.Contracts;

namespace Carina.Infrastructure.Driver;

public sealed class DriverIpcClient
    : IDriverClient, IRecordingMoveDriver, IRecordingDiskDriver, IConditionalAccessCardReader, ICardReaderStatusReader, IDisposable
{
    public static readonly TimeSpan RequestPatience = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan SessionStartPatience = TimeSpan.FromSeconds(30);

    private readonly HttpClient http;

    private readonly ILogger<DriverIpcClient> logger;

    private readonly IDiskAnswerHook disks;

    private readonly DriverSocketPath socketPath;

    public DriverIpcClient(
        IOptions<DriverOptions> driverOptions,
        ILogger<DriverIpcClient> logger,
        IDiskAnswerHook disks)
    {
        ArgumentNullException.ThrowIfNull(driverOptions);
        ArgumentNullException.ThrowIfNull(disks);

        this.logger = logger;
        this.disks = disks;
        socketPath = new DriverSocketPath(driverOptions.Value.SocketPath!);

        http = new HttpClient(
            new SocketsHttpHandler
            {
                ConnectCallback = async (_, cancellationToken) =>
                {
                    var socket = new Socket(
                        AddressFamily.Unix,
                        SocketType.Stream,
                        ProtocolType.Unspecified);

                    try
                    {
                        await socket.ConnectAsync(
                            new UnixDomainSocketEndPoint(socketPath.Value),
                            cancellationToken);
                    }
                    catch
                    {
                        socket.Dispose();

                        throw;
                    }

                    return new NetworkStream(socket, ownsSocket: true);
                },
            })
        {
            BaseAddress = new Uri("http://driver"),
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    public Task<DriverCall<DriverHello>> GetHealthAsync(CancellationToken cancellationToken)
        => GetAsync(DriverEndpoints.Health, DriverJson.Context.DriverHello, cancellationToken);

    public Task<DriverCall<IReadOnlyList<TunerSnapshot>>> GetTunersAsync(
        CancellationToken cancellationToken)
        => GetAsync(
            DriverEndpoints.Tuners,
            DriverJson.Context.IReadOnlyListTunerSnapshot,
            cancellationToken);

    public Task<DriverCall<IReadOnlyList<DetectedDeviceDto>>> GetDetectedDevicesAsync(
        CancellationToken cancellationToken)
        => DeclaredGetAsync(
            DriverCapabilities.DeviceDetection,
            DriverEndpoints.DevicesDetected,
            DriverJson.Context.IReadOnlyListDetectedDeviceDto,
            cancellationToken);

    public async Task<DriverCall<IReadOnlyList<StorageRootDto>>> GetStorageAsync(
        CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<StorageRootDto>> call = await DeclaredGetAsync(
            DriverCapabilities.Storage,
            DriverEndpoints.Storage,
            DriverJson.Context.IReadOnlyListStorageRootDto,
            cancellationToken);

        if (call.TryGetValue(out IReadOnlyList<StorageRootDto>? answered))
        {
            await disks.StorageAnsweredAsync(answered, cancellationToken);
        }

        return call;
    }

    public async Task<DriverCall<IReadOnlyList<StorageDiskDto>>> GetDisksAsync(CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<StorageDiskDto>> call = await DeclaredGetAsync(
            DriverCapabilities.RecordingDisks,
            DriverEndpoints.Disks,
            DriverJson.Context.IReadOnlyListStorageDiskDto,
            cancellationToken);

        if (call.TryGetValue(out IReadOnlyList<StorageDiskDto>? answered))
        {
            await disks.DisksAnsweredAsync(answered, cancellationToken);
        }

        return call;
    }

    public async Task<DriverCall<StorageDiskDto>> PrepareDiskAsync(string folder, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);

        if (await UndeclaredAsync(DriverCapabilities.RecordingDisks, cancellationToken) is { } undeclared)
        {
            return DriverCall<StorageDiskDto>.Refused(undeclared);
        }

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using JsonContent body = JsonContent.Create(
                new PrepareDiskRequest { Folder = folder },
                DriverJson.Context.PrepareDiskRequest);
            using HttpResponseMessage response = await http.PostAsync(DriverEndpoints.Disks, body, patience.Token);

            return await ReadAsync(response, DriverJson.Context.StorageDiskDto, bodyRequired: true, patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<StorageDiskDto>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public Task<DriverCall<DriverLogsDto>> GetLogsAsync(long after, int limit, CancellationToken cancellationToken)
        => DeclaredGetAsync(
            DriverCapabilities.Logs,
            DriverEndpoints.LogsAfter(after, limit),
            DriverJson.Context.DriverLogsDto,
            cancellationToken);

    public Task<DriverCall<DriverLogsDto>> GetBootLogsAsync(
        string bootId,
        long after,
        int limit,
        CancellationToken cancellationToken)
        => WireName.IsUsable(bootId)
            ? DeclaredGetAsync(
                DriverCapabilities.PreviousBootLogs,
                DriverEndpoints.LogsOfBoot(bootId, after, limit),
                DriverJson.Context.DriverLogsDto,
                cancellationToken)
            : Task.FromResult(DriverCall<DriverLogsDto>.Refused(
                new DriverProblem("badBoot", [$"A boot of the driver is named by {WireName.Description}; '{bootId}' is not."])));

    public Task<DriverCall<ConditionalAccessCardDto>> GetConditionalAccessCardAsync(
        CancellationToken cancellationToken)
        => DeclaredGetAsync(
            DriverCapabilities.CardIdentification,
            DriverEndpoints.ConditionalAccessCard,
            DriverJson.Context.ConditionalAccessCardDto,
            cancellationToken);

    public Task<DriverCall<CardReaderDto>> GetCardReaderAsync(CancellationToken cancellationToken)
        => DeclaredGetAsync(
            DriverCapabilities.CardReaderStatus,
            DriverEndpoints.CardReader,
            DriverJson.Context.CardReaderDto,
            cancellationToken);

    public Task<DriverCall<TunerLedgerDto>> GetTunerLedgerAsync(CancellationToken cancellationToken)
        => DeclaredGetAsync(
            DriverCapabilities.TunerLedger,
            DriverEndpoints.TunerLedger,
            DriverJson.Context.TunerLedgerDto,
            cancellationToken);

    public async Task<DriverCall<TunerLedgerDto>> ReplaceTunerLedgerAsync(
        IReadOnlyList<TunerConfigEntry> tuners,
        string? expectedSavedHash,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tuners);

        if (await UndeclaredAsync(DriverCapabilities.TunerLedger, cancellationToken) is { } undeclared)
        {
            return DriverCall<TunerLedgerDto>.Refused(undeclared);
        }

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using HttpRequestMessage request = new(HttpMethod.Put, DriverEndpoints.Tuners)
            {
                Content = JsonContent.Create(tuners, DriverJson.Context.IReadOnlyListTunerConfigEntry),
            };

            if (expectedSavedHash is not null)
            {
                request.Headers.TryAddWithoutValidation(DriverEndpoints.LedgerRevisionHeader, expectedSavedHash);
            }

            using HttpResponseMessage response = await http.SendAsync(request, patience.Token);

            return await ReadAsync(
                response,
                DriverJson.Context.TunerLedgerDto,
                bodyRequired: true,
                patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<TunerLedgerDto>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public async Task<DriverCall<TunerLedgerDto>> SwitchLnbPowerAsync(
        string deviceId,
        bool on,
        CancellationToken cancellationToken)
    {
        if (new TunerConfigEntry { DeviceId = deviceId }.Validate() is { Count: > 0 } malformed)
        {
            return DriverCall<TunerLedgerDto>.Refused(new DriverProblem("badDeviceId", malformed));
        }

        if (await UndeclaredAsync(DriverCapabilities.LnbPowerSwitch, cancellationToken) is { } undeclared)
        {
            return DriverCall<TunerLedgerDto>.Refused(undeclared);
        }

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using JsonContent body = JsonContent.Create(
                new TunerLnbPowerRequest { LnbPower = on },
                DriverJson.Context.TunerLnbPowerRequest);
            using HttpResponseMessage response = await http.PutAsync(
                $"{DriverEndpoints.Tuner(deviceId)}/{DriverEndpoints.LnbPower}",
                body,
                patience.Token);

            return await ReadAsync(
                response,
                DriverJson.Context.TunerLedgerDto,
                bodyRequired: true,
                patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<TunerLedgerDto>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public async Task<DriverCall<DriverRestartDto>> RequestRestartAsync(
        CancellationToken cancellationToken)
    {
        if (await UndeclaredAsync(DriverCapabilities.GracefulRestart, cancellationToken)
            is { } undeclared)
        {
            return DriverCall<DriverRestartDto>.Refused(undeclared);
        }

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using HttpResponseMessage response = await http.PostAsync(
                DriverEndpoints.Restart,
                content: null,
                patience.Token);

            return await ReadAsync(
                response,
                DriverJson.Context.DriverRestartDto,
                bodyRequired: true,
                patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<DriverRestartDto>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public async Task<DriverCall<TunerSnapshot>> ToggleTunerAsync(
        string deviceId,
        bool disabled,
        CancellationToken cancellationToken)
    {
        if (new TunerConfigEntry { DeviceId = deviceId }.Validate() is { Count: > 0 } malformed)
        {
            return DriverCall<TunerSnapshot>.Refused(new DriverProblem("badDeviceId", malformed));
        }

        if (await UndeclaredAsync(DriverCapabilities.LiveTunerToggle, cancellationToken) is { } undeclared)
        {
            return DriverCall<TunerSnapshot>.Refused(undeclared);
        }

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using JsonContent body = JsonContent.Create(
                new TunerToggleRequest { Disabled = disabled },
                DriverJson.Context.TunerToggleRequest);
            using HttpResponseMessage response = await http.PatchAsync(DriverEndpoints.Tuner(deviceId), body, patience.Token);

            return await ReadAsync(
                response,
                DriverJson.Context.TunerSnapshot,
                bodyRequired: true,
                patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<TunerSnapshot>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public Task<DriverCall<IReadOnlyList<SessionSnapshot>>> GetActiveSessionsAsync(
        CancellationToken cancellationToken)
        => GetAsync(
            DriverEndpoints.Sessions,
            DriverJson.Context.IReadOnlyListSessionSnapshot,
            cancellationToken);

    public Task<DriverCall<SessionSnapshot>> GetSessionAsync(
        SessionId sessionId,
        CancellationToken cancellationToken)
        => GetAsync(
            DriverEndpoints.Session(sessionId),
            DriverJson.Context.SessionSnapshot,
            cancellationToken);

    public Task<DriverCall<IReadOnlyList<DiagnosticSnapshot>>> GetDiagnosticsAsync(
        CancellationToken cancellationToken)
        => GetAsync(
            DriverEndpoints.Diagnostics,
            DriverJson.Context.IReadOnlyListDiagnosticSnapshot,
            cancellationToken);

    public async Task<DriverCall<SessionSnapshot>> StartSessionAsync(
        StartSessionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        StartSessionRequest agreed = request;

        if (SessionPurposes.Capability(request.Purpose) is { } purposeCapability)
        {
            DriverCall<DriverHello> health = await GetHealthAsync(cancellationToken);

            if (health.TryGetValue(out DriverHello? hello))
            {
                SessionPurpose purpose = SessionPurposes.AgreedWith(hello, request.Purpose);

                if (purpose is SessionPurpose.Unspecified)
                {
                    return DriverCall<SessionSnapshot>.Refused(Undeclared(purposeCapability));
                }

                agreed = request with { Purpose = purpose };
            }
        }

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken, SessionStartPatience);
            using JsonContent body = JsonContent.Create(agreed, DriverJson.Context.StartSessionRequest);
            using HttpResponseMessage response = await http.PostAsync(DriverEndpoints.Sessions, body, patience.Token);

            return await ReadAsync(
                response,
                DriverJson.Context.SessionSnapshot,
                bodyRequired: true,
                patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<SessionSnapshot>.Unreachable(WhyUnreachable(error, SessionStartPatience), error);
        }
    }

    public async Task<DriverCall<SessionSnapshot>> ExtendSessionAsync(
        SessionId sessionId,
        DateTimeOffset endsAt,
        CancellationToken cancellationToken)
    {
        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using JsonContent body = JsonContent.Create(
                new ExtendSessionRequest { EndsAt = endsAt },
                DriverJson.Context.ExtendSessionRequest);
            using HttpResponseMessage response = await http.PatchAsync(
                DriverEndpoints.Session(sessionId),
                body,
                patience.Token);

            return await ReadAsync(
                response,
                DriverJson.Context.SessionSnapshot,
                bodyRequired: true,
                patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<SessionSnapshot>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public async Task<DriverCall<SessionSnapshot>> StopSessionAsync(
        SessionId sessionId,
        string reason,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using HttpResponseMessage response = await http.DeleteAsync(
                $"{DriverEndpoints.Session(sessionId)}?reason={Uri.EscapeDataString(reason)}",
                patience.Token);

            return await ReadAsync(
                response,
                DriverJson.Context.SessionSnapshot,
                bodyRequired: false,
                patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<SessionSnapshot>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public async Task<DriverCall<RecordingErasedDto>> EraseRecordingAsync(
        string recordingId,
        string outputRoot,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recordingId);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRoot);

        if (await UndeclaredAsync(DriverCapabilities.RecordingErasure, cancellationToken) is { } undeclared)
        {
            return DriverCall<RecordingErasedDto>.Refused(undeclared);
        }

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using HttpResponseMessage response = await http.DeleteAsync(
                $"{DriverEndpoints.Recording(recordingId)}"
                + $"?{DriverEndpoints.OutputRootQuery}={Uri.EscapeDataString(outputRoot)}",
                patience.Token);

            return await ReadAsync(
                response,
                DriverJson.Context.RecordingErasedDto,
                bodyRequired: true,
                patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<RecordingErasedDto>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public async Task<DriverCall<StrayFileErasedDto>> EraseStrayFileAsync(
        StrayFileErasureRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (await UndeclaredAsync(DriverCapabilities.StrayFileErasure, cancellationToken) is { } undeclared)
        {
            return DriverCall<StrayFileErasedDto>.Refused(undeclared);
        }

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using JsonContent body = JsonContent.Create(request, DriverJson.Context.StrayFileErasureRequest);
            using HttpResponseMessage response = await http.PostAsync(DriverEndpoints.StrayFiles, body, patience.Token);

            return await ReadAsync(
                response,
                DriverJson.Context.StrayFileErasedDto,
                bodyRequired: true,
                patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<StrayFileErasedDto>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public async Task<DriverCall<RecordingMoveDto>> BeginMoveAsync(
        RecordingMoveRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (await UndeclaredAsync(DriverCapabilities.RecordingDisks, cancellationToken) is { } undeclared)
        {
            return DriverCall<RecordingMoveDto>.Refused(undeclared);
        }

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using JsonContent body = JsonContent.Create(request, DriverJson.Context.RecordingMoveRequest);
            using HttpResponseMessage response = await http.PostAsync(DriverEndpoints.Moves, body, patience.Token);

            return await ReadAsync(response, DriverJson.Context.RecordingMoveDto, bodyRequired: true, patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<RecordingMoveDto>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public Task<DriverCall<IReadOnlyList<RecordingMoveDto>>> GetMovesAsync(CancellationToken cancellationToken)
        => DeclaredGetAsync(
            DriverCapabilities.RecordingDisks,
            DriverEndpoints.Moves,
            DriverJson.Context.IReadOnlyListRecordingMoveDto,
            cancellationToken);

    public async Task<DriverCall<IReadOnlyList<RecordingMoveDto>>> StopMovesAsync(CancellationToken cancellationToken)
    {
        if (await UndeclaredAsync(DriverCapabilities.RecordingDisks, cancellationToken) is { } undeclared)
        {
            return DriverCall<IReadOnlyList<RecordingMoveDto>>.Refused(undeclared);
        }

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using HttpResponseMessage response = await http.DeleteAsync(DriverEndpoints.Moves, patience.Token);

            return await ReadAsync(
                response,
                DriverJson.Context.IReadOnlyListRecordingMoveDto,
                bodyRequired: true,
                patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<IReadOnlyList<RecordingMoveDto>>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public async Task<DriverCall<RecordingErasedDto>> EraseMoveSourceAsync(
        string recordingId,
        string from,
        string to,
        CancellationToken cancellationToken)
    {
        if (new[] { recordingId, from, to }.FirstOrDefault(name => !WireName.IsUsable(name)) is { } unusable)
        {
            return DriverCall<RecordingErasedDto>.Refused(new DriverProblem(
                SessionRefusalTitles.Rejected,
                [$"A recording and a disk are each named by {WireName.Description}; '{unusable}' is not."]));
        }

        if (await UndeclaredAsync(DriverCapabilities.RecordingDisks, cancellationToken) is { } undeclared)
        {
            return DriverCall<RecordingErasedDto>.Refused(undeclared);
        }

        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using HttpResponseMessage response = await http.DeleteAsync(
                DriverEndpoints.MoveSource(recordingId, from, to),
                patience.Token);

            return await ReadAsync(response, DriverJson.Context.RecordingErasedDto, bodyRequired: true, patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<RecordingErasedDto>.Unreachable(WhyUnreachable(error), error);
        }
    }

    public Task<DriverCall<Stream>> OpenSessionStreamAsync(
        SessionId sessionId,
        string? subscriber,
        CancellationToken cancellationToken)
    {
        string path = DriverEndpoints.SessionStream(sessionId);
        string target = subscriber is null
            ? path
            : $"{path}?{DriverEndpoints.SubscriberQuery}={Uri.EscapeDataString(subscriber)}";

        return OpenAsync(target, cancellationToken);
    }

    public Task<DriverCall<Stream>> OpenEventsAsync(CancellationToken cancellationToken)
        => OpenAsync(DriverEndpoints.Events, cancellationToken);

    public void Dispose() => http.Dispose();

    private async Task<DriverCall<T>> DeclaredGetAsync<T>(
        string capability,
        string path,
        JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken)
        where T : class
    {
        if (await UndeclaredAsync(capability, cancellationToken) is { } undeclared)
        {
            return DriverCall<T>.Refused(undeclared);
        }

        return await GetAsync(path, typeInfo, cancellationToken);
    }

    private async Task<DriverProblem?> UndeclaredAsync(
        string capability,
        CancellationToken cancellationToken)
    {
        DriverCall<DriverHello> health = await GetHealthAsync(cancellationToken);

        if (health.TryGetValue(out DriverHello? hello) && !hello.Supports(capability))
        {
            return Undeclared(capability);
        }

        return null;
    }

    private static DriverProblem Undeclared(string capability) =>
        new(
            SessionRefusalTitles.CapabilityMissing,
            [$"This driver does not declare '{capability}'; update the driver to use it."]);

    private async Task<DriverCall<T>> GetAsync<T>(
        string path,
        JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            using CancellationTokenSource patience = Patience(cancellationToken);
            using HttpResponseMessage response = await http.GetAsync(path, patience.Token);

            return await ReadAsync(response, typeInfo, bodyRequired: true, patience.Token);
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<T>.Unreachable(WhyUnreachable(error), error);
        }
    }

    private async Task<DriverCall<Stream>> OpenAsync(string path, CancellationToken cancellationToken)
    {
        CancellationTokenSource patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bool handedOver = false;

        try
        {
            patience.CancelAfter(RequestPatience);

            HttpResponseMessage response = await http.GetAsync(
                path,
                HttpCompletionOption.ResponseHeadersRead,
                patience.Token);

            if (!response.IsSuccessStatusCode)
            {
                using (response)
                {
                    return DriverCall<Stream>.Refused(await ProblemInAsync(response, patience.Token));
                }
            }

            patience.CancelAfter(Timeout.InfiniteTimeSpan);

            Stream stream = await response.Content.ReadAsStreamAsync(patience.Token);
            handedOver = true;

            return DriverCall<Stream>.Reached(new OwnedStream(stream, response, patience));
        }
        catch (Exception error) when (IsTransport(error, cancellationToken))
        {
            return DriverCall<Stream>.Unreachable(WhyUnreachable(error), error);
        }
        finally
        {
            if (!handedOver)
            {
                patience.Dispose();
            }
        }
    }

    private static async Task<DriverCall<T>> ReadAsync<T>(
        HttpResponseMessage response,
        JsonTypeInfo<T> typeInfo,
        bool bodyRequired,
        CancellationToken cancellationToken)
        where T : class
    {
        int status = (int)response.StatusCode;

        if (!response.IsSuccessStatusCode)
        {
            return DriverCall<T>.Refused(await ProblemInAsync(response, cancellationToken));
        }

        byte[] body = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        if (body.Length == 0)
        {
            return bodyRequired
                ? DriverCall<T>.Unreachable(
                    $"The driver answered {status} with no body for a call that needs one.")
                : DriverCall<T>.Reached(null);
        }

        T? value = JsonSerializer.Deserialize(body, typeInfo);

        return value is null
            ? DriverCall<T>.Unreachable($"The driver answered {status} with a body that reads as nothing.")
            : DriverCall<T>.Reached(value);
    }

    private static async Task<DriverProblem> ProblemInAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            byte[] body = await response.Content.ReadAsByteArrayAsync(cancellationToken);

            if (body.Length > 0)
            {
                DriverProblem? problem = JsonSerializer.Deserialize(body, DriverJson.Context.DriverProblem);

                if (problem is not null)
                {
                    return problem;
                }
            }
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException)
        {
        }

        return DriverProblem.ForStatus((int)response.StatusCode);
    }

    private static CancellationTokenSource Patience(CancellationToken cancellationToken)
        => Patience(cancellationToken, RequestPatience);

    private static CancellationTokenSource Patience(CancellationToken cancellationToken, TimeSpan waited)
    {
        CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(waited);

        return source;
    }

    private static bool IsTransport(Exception error, CancellationToken cancellationToken)
        => !cancellationToken.IsCancellationRequested
           && error is HttpRequestException
               or SocketException
               or IOException
               or JsonException
               or OperationCanceledException;

    private string WhyUnreachable(Exception error)
        => WhyUnreachable(error, RequestPatience);

    private string WhyUnreachable(Exception error, TimeSpan waited)
    {
        string reason = Reason(error, waited);

        logger.LogDebug(
            error,
            "The driver could not be reached over {Socket}; the caller is told {Reason}",
            socketPath.Value,
            reason);

        return reason;
    }

    private static string Reason(Exception error, TimeSpan waited)
    {
        if (error is OperationCanceledException)
        {
            return $"The driver did not answer within {waited.TotalSeconds:0} seconds.";
        }

        if (SocketErrorIn(error) is { } refused)
        {
            return $"The driver's socket could not be reached ({refused}).";
        }

        return error is JsonException
            ? "The driver answered with something this app could not read."
            : "The driver could not be reached over its socket.";
    }

    private static SocketError? SocketErrorIn(Exception error)
    {
        for (Exception? walking = error; walking is not null; walking = walking.InnerException)
        {
            if (walking is SocketException socket)
            {
                return socket.SocketErrorCode;
            }
        }

        return null;
    }

    private sealed class OwnedStream(
        Stream inner,
        HttpResponseMessage response,
        CancellationTokenSource patience) : Stream
    {
        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
            => inner.Read(buffer, offset, count);

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
            => inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
            => inner.ReadAsync(buffer, cancellationToken);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
                patience.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
