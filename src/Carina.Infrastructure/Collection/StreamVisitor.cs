using System.Buffers;
using System.Globalization;

using Carina.Broadcast.Tables;
using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.Programmes;
using Carina.Infrastructure.Driver;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Collection;

public sealed record VisitResult(
    VisitOutcome Outcome,
    ProgrammesWritten Written,
    string? Detail)
{
    public long UnreadablePackets { get; init; }

    public int RejectedSections { get; init; }

    public int RejectedTables { get; init; }

    public bool WorthWaitingOut { get; init; }

    public VisitEnding Ending { get; init; }

    public Exception? Cause { get; init; }

    public Exception? Thrown { get; init; }

    public IReadOnlyList<ServiceDescriptionTable> Descriptions { get; init; } = [];

    public IReadOnlyList<ScheduleTally> Tally { get; init; } = [];
}

public sealed class StreamVisitor(
    IDriverClient driver,
    ProgrammeWriter writer,
    CollectionSettings settings,
    TimeProvider clock,
    ILogger<StreamVisitor> logger)
{
    public async Task<VisitResult> VisitAsync(
        TuningParameters tuning,
        bool hurried,
        CancellationToken abort)
    {
        ArgumentNullException.ThrowIfNull(tuning);

        SessionId sessionId = SessionId.Parse($"epg-{Guid.NewGuid():n}");
        TuneParams tune = tuning.Typed();
        DriverCall<SessionSnapshot> start = await driver.StartSessionAsync(
            new StartSessionRequest
            {
                SessionId = sessionId,
                Purpose = hurried ? SessionPurpose.SurveyNow : SessionPurpose.Survey,
                Tuning = tune.ToLegacyRequest(),
                Tune = tune,
            },
            abort);

        if (!start.TryGetValue(out SessionSnapshot? session))
        {
            return new VisitResult(
                SessionRefusalReading.Of(start.Problem),
                new ProgrammesWritten(0, 0, 0),
                Said(start, "the driver described no session"))
            {
                WorthWaitingOut = SessionRefusalReading.IsWorthWaitingOut(start.Problem),
                Ending = start.Outcome is DriverCallOutcome.Unreachable
                    ? VisitEnding.DriverUnreachable
                    : VisitEnding.SessionRefused,
                Cause = start.Cause,
            };
        }

        VisitResult? visit = null;

        try
        {
            visit = session.State is SessionState.Failed
                ? new VisitResult(
                    SessionRefusalReading.TuneFailureIn(session) switch
                    {
                        TuneFailureKind.NoData => VisitOutcome.NoBytes,
                        _ => VisitOutcome.NoLock,
                    },
                    new ProgrammesWritten(0, 0, 0),
                    session.FailureCause ?? session.FirstFault ?? "the driver could not tune this channel")
                {
                    Ending = VisitEnding.TuneFailed,
                }
                : await ReadAsync(session.SessionId, abort);

            return visit;
        }
        finally
        {
            DriverCall<SessionSnapshot> stopped = await driver.StopSessionAsync(
                session.SessionId,
                "the visit is over",
                CancellationToken.None);

            SessionStopTelling.TellIfNotReached(
                logger,
                stopped,
                "guide",
                session.SessionId,
                visit?.Ending is VisitEnding.StreamBroke);
        }
    }

    private async Task<VisitResult> ReadAsync(SessionId sessionId, CancellationToken abort)
    {
        DriverCall<Stream> opened = await driver.OpenSessionStreamAsync(sessionId, DriverEndpoints.SurveySubscriber, abort);

        if (!opened.TryGetValue(out Stream? stream))
        {
            return new VisitResult(
                VisitOutcome.NoBytes,
                new ProgrammesWritten(0, 0, 0),
                Said(opened, "the driver opened no stream"))
            {
                Ending = VisitEnding.StreamNotOpened,
                Cause = opened.Cause,
            };
        }

        var harvest = new StreamHarvest(clock);
        bool anyBytes = false;
        bool interrupted = false;
        string? ended = null;
        VisitEnding ending = VisitEnding.Unsaid;
        Exception? broke = null;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 188);
        using CancellationTokenSource reading = CancellationTokenSource.CreateLinkedTokenSource(abort);

        reading.CancelAfter(settings.LongestVisit);

        try
        {
            await using Stream visited = stream;

            while (!harvest.CanLetGo)
            {
                int got = await visited.ReadAsync(buffer, reading.Token);

                if (got == 0)
                {
                    interrupted = anyBytes;
                    ended = anyBytes ? "the stream ended before the guide was whole" : "the stream ended without a byte";
                    ending = VisitEnding.StreamEnded;

                    break;
                }

                anyBytes = true;
                harvest.Push(buffer.AsSpan(0, got));
            }
        }
        catch (OperationCanceledException) when (abort.IsCancellationRequested)
        {
            interrupted = true;
            ended = "the walk was called off while the stream was read";
            ending = VisitEnding.CalledOff;
        }
        catch (OperationCanceledException)
        {
            ended = string.Create(
                CultureInfo.InvariantCulture,
                $"the guide was not whole after the {settings.LongestVisit} a visit may last");
            ending = VisitEnding.VisitRanOutOfTime;
        }
        catch (IOException failure)
        {
            interrupted = true;
            ended = "the stream broke off while it was read";
            ending = VisitEnding.StreamBroke;
            broke = failure;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        DriverCall<IReadOnlyList<TunerSnapshot>>? tuners = !anyBytes && !interrupted
            ? await driver.GetTunersAsync(abort)
            : null;

        if (LockWasLost(tuners, sessionId))
        {
            return new VisitResult(
                VisitOutcome.NoLock,
                new ProgrammesWritten(0, 0, 0),
                "the tuner reported no lock and no byte arrived")
            {
                Ending = VisitEnding.LockLost,
            };
        }

        HarvestedStream done = harvest.Conclude(interrupted, anyBytes);

        using CancellationTokenSource writing = new(settings.LongestVisit);

        try
        {
            ProgrammesWritten written = done.Tables.Count > 0
                ? await writer.WriteAsync(done.Tables, done.Progress.HeardWhole(), writing.Token)
                : new ProgrammesWritten(0, 0, 0);

            return Counted(done, new VisitResult(done.Outcome, written, Gathers(done.Outcome) ? null : ended) with
            {
                Descriptions = done.Descriptions,
                Tally = done.Progress.Tally(),
                Ending = Gathers(done.Outcome) ? VisitEnding.Unsaid : ending,
                Cause = broke ?? tuners?.Cause,
            });
        }
        catch (OperationCanceledException tookTooLong) when (writing.IsCancellationRequested)
        {
            return Counted(done, new VisitResult(
                VisitOutcome.Interrupted,
                new ProgrammesWritten(0, 0, 0),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"writing the guide down was still going after {settings.LongestVisit}")) with
            {
                Ending = VisitEnding.WritingRanOutOfTime,
                Cause = tookTooLong,
            });
        }
    }

    private static bool Gathers(VisitOutcome outcome) => outcome is VisitOutcome.Complete or VisitOutcome.BasicOnly;

    private static VisitResult Counted(HarvestedStream done, VisitResult visit)
        => visit with
        {
            UnreadablePackets = done.UnreadablePackets,
            RejectedSections = done.RejectedSections,
            RejectedTables = done.RejectedTables,
        };

    private static string Said<T>(DriverCall<T> call, string otherwise)
    {
        if (call.Problem is { } problem)
        {
            return problem.Problems.Count > 0 ? $"{problem.Title}: {string.Join(" ", problem.Problems)}" : problem.Title;
        }

        return call.Failure ?? otherwise;
    }

    private static bool LockWasLost(DriverCall<IReadOnlyList<TunerSnapshot>>? tuners, SessionId sessionId)
    {
        if (tuners is null || !tuners.TryGetValue(out IReadOnlyList<TunerSnapshot>? snapshots))
        {
            return false;
        }

        SignalQualityDto? quality = snapshots
            .FirstOrDefault(tuner => tuner.CurrentSession?.SessionId == sessionId)?
            .SignalQuality;

        return quality?.Lock is SignalLock.NotLocked;
    }
}
