using System.Buffers;

using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.Scans;
using Carina.Infrastructure.Collection;
using Carina.Infrastructure.Driver;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Scanning;

public sealed class TunedStreamProbe(IDriverClient driver, ScanSettings settings, TimeProvider clock, ILogger logger)
{
    private static readonly IReadOnlyList<string> BusyRefusals =
        ["noDeviceFree", "deviceBusy", "deviceUnavailable"];

    public async Task<StreamProbe> ProbeAsync(
        TuningParameters tuning,
        CancellationToken deadline,
        CancellationToken abort)
    {
        ArgumentNullException.ThrowIfNull(tuning);

        SessionId sessionId = SessionId.Parse($"scan-{Guid.NewGuid():n}");
        TuneParams tune = tuning.Typed();
        DriverCall<SessionSnapshot> start = await driver.StartSessionAsync(
            new StartSessionRequest
            {
                SessionId = sessionId,
                Purpose = SessionPurpose.Scan,
                Tuning = tune.ToLegacyRequest(),
                Tune = tune,
            },
            abort);

        switch (start.Outcome)
        {
            case DriverCallOutcome.Unreachable:
                return StreamProbe.DriverUnreachable(start.Failure!, start.Cause);

            case DriverCallOutcome.Refused:
                return Refused(start.Problem!);
        }

        if (!start.TryGetValue(out SessionSnapshot? session))
        {
            return StreamProbe.DriverUnreachable("The driver accepted the scan session but described none.");
        }

        StreamProbe? probed = null;

        try
        {
            probed = session.State is SessionState.Failed
                ? StreamProbe.Attempted(
                    SessionRefusalReading.TuneFailureIn(session) switch
                    {
                        TuneFailureKind.NoData => ScanAttemptOutcome.LockedWithoutData,
                        _ => ScanAttemptOutcome.NoLock,
                    },
                    session.FailureCause ?? session.FirstFault ?? "The driver could not tune this channel.")
                : await ReadAsync(tuning, session.SessionId, deadline, abort);

            return probed;
        }
        finally
        {
            DriverCall<SessionSnapshot> stopped = await driver.StopSessionAsync(
                session.SessionId,
                "the walk moves on",
                CancellationToken.None);

            SessionStopTelling.TellIfNotReached(
                logger,
                stopped,
                "scan",
                session.SessionId,
                probed?.Verdict is ProbeVerdict.DriverUnreachable);
        }
    }

    private static StreamProbe Refused(DriverProblem problem)
    {
        string detail = $"{problem.Title}: {string.Join(" ", problem.Problems)}";

        return BusyRefusals.Contains(problem.Title, StringComparer.Ordinal)
            ? StreamProbe.TunersBusy(detail)
            : StreamProbe.Attempted(ScanAttemptOutcome.NoLock, detail);
    }

    private async Task<StreamProbe> ReadAsync(
        TuningParameters tuning,
        SessionId sessionId,
        CancellationToken deadline,
        CancellationToken abort)
    {
        DriverCall<Stream> opened = await driver.OpenSessionStreamAsync(
            sessionId,
            DriverEndpoints.SurveySubscriber,
            abort);

        if (opened.Outcome is DriverCallOutcome.Unreachable)
        {
            return StreamProbe.DriverUnreachable(opened.Failure!, opened.Cause);
        }

        if (!opened.TryGetValue(out Stream? stream))
        {
            return StreamProbe.Attempted(
                ScanAttemptOutcome.LockedWithoutData,
                opened.Problem is { } problem
                    ? $"{problem.Title}: {string.Join(" ", problem.Problems)}"
                    : "The driver opened no transport stream for this session.") with
            {
                Measurement = (await MeasureAsync(sessionId, abort)).Measurement,
            };
        }

        var harvest = new TableHarvest();

        await using (stream)
        {
            await HarvestAsync(sessionId, stream, harvest, deadline, abort);
        }

        (SignalMeasurement? measurement, bool lostLock) = await MeasureAsync(sessionId, abort);

        if (harvest.Bytes == 0 && lostLock)
        {
            return StreamProbe.Attempted(
                ScanAttemptOutcome.NoLock,
                "The frontend never reported a lock on this channel.") with
            {
                Measurement = measurement,
            };
        }

        return Classify(tuning, harvest) with { Measurement = measurement };
    }

    private async Task HarvestAsync(
        SessionId sessionId,
        Stream stream,
        TableHarvest harvest,
        CancellationToken deadline,
        CancellationToken abort)
    {
        using CancellationTokenSource reading = CancellationTokenSource.CreateLinkedTokenSource(deadline, abort);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(settings.ReadBufferSize);

        try
        {
            while (!harvest.IsComplete)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(0, settings.ReadBufferSize), reading.Token);

                if (read == 0)
                {
                    return;
                }

                harvest.Push(buffer.AsSpan(0, read));
            }
        }
        catch (OperationCanceledException) when (!abort.IsCancellationRequested)
        {
        }
        catch (IOException broke)
        {
            logger.LogWarning(
                broke,
                "The stream of scan session {SessionId} broke off while it was read; the attempt is judged on the "
                + "{Bytes} byte(s) that arrived before that.",
                sessionId.Value,
                harvest.Bytes);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static StreamProbe Classify(TuningParameters tuning, TableHarvest harvest)
    {
        if (harvest.Bytes == 0)
        {
            return StreamProbe.Attempted(
                ScanAttemptOutcome.LockedWithoutData,
                "The frontend locked but the demux delivered no bytes.");
        }

        if (harvest.Network is not { } network || harvest.Description is not { } description)
        {
            return StreamProbe.Attempted(ScanAttemptOutcome.IncompleteTables, harvest.Describe());
        }

        var observed = new TransportStreamId(description.TransportStreamId);

        if (tuning.TransportStreamId is { } wanted && !wanted.Equals(observed))
        {
            return StreamProbe.Attempted(
                ScanAttemptOutcome.UnexpectedStream,
                $"This slot was tuned for stream {wanted.Value} but carries stream {observed.Value}.") with
            {
                ObservedTransportStreamId = observed,
                Network = network,
                Description = description,
            };
        }

        if (!network.Carries(description.TransportStreamId))
        {
            return StreamProbe.Attempted(
                ScanAttemptOutcome.UnexpectedStream,
                $"The service description names stream {observed.Value},"
                + $" which network {network.NetworkId} does not list as its own.") with
            {
                ObservedTransportStreamId = observed,
                Network = network,
                Description = description,
            };
        }

        return StreamProbe.Attempted(ScanAttemptOutcome.Succeeded) with
        {
            ObservedTransportStreamId = observed,
            Network = network,
            Description = description,
        };
    }

    private async Task<(SignalMeasurement? Measurement, bool LostLock)> MeasureAsync(
        SessionId sessionId,
        CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<TunerSnapshot>> tuners = await driver.GetTunersAsync(cancellationToken);

        if (!tuners.TryGetValue(out IReadOnlyList<TunerSnapshot>? snapshots))
        {
            logger.LogWarning(
                tuners.Cause,
                "The signal of scan session {SessionId} could not be measured ({Outcome}: {Problem}); the attempt is "
                + "written down without it.",
                sessionId.Value,
                tuners.Outcome,
                tuners.Problem?.Title ?? tuners.Failure);

            return (null, false);
        }

        SignalQualityDto? quality = snapshots
            .FirstOrDefault(tuner => tuner.CurrentSession?.SessionId == sessionId)?
            .SignalQuality;

        if (quality is null)
        {
            return (null, false);
        }

        DateTime measuredAt = (quality.MeasuredAt ?? clock.GetUtcNow()).UtcDateTime;

        if (quality.Lock is not SignalLock.Locked)
        {
            return (SignalMeasurement.WithoutLock(measuredAt), quality.Lock is SignalLock.NotLocked);
        }

        LayerBitErrorCounts? layer = quality.PostViterbiBitErrors.OrderBy(counts => counts.Layer).FirstOrDefault();

        return (
            SignalMeasurement.WithLock(
                measuredAt,
                quality.CnrMilliDecibels,
                layer?.ErrorBits,
                layer?.TotalBits),
            false);
    }
}
