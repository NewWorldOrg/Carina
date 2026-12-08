using System.Buffers;

using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Infrastructure.Collection;
using Carina.Infrastructure.Driver;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Logos;

public sealed record LogoVisitResult(
    LogoVisitOutcome Outcome,
    IReadOnlyList<HarvestedLogo> Logos,
    IReadOnlyList<HarvestedLogoLink> Links)
{
    public static LogoVisitResult NothingCameOfIt(
        LogoVisitOutcome outcome,
        VisitEnding ending,
        string reason,
        Exception? cause = null)
        => new(outcome, [], []) { Ending = ending, Reason = reason, Cause = cause };

    public bool WorthWaitingOut { get; init; }

    public VisitEnding Ending { get; init; }

    public string? Reason { get; init; }

    public Exception? Cause { get; init; }
}

public sealed class LogoVisitor(
    IDriverClient driver,
    LogoSweepSettings settings,
    TimeProvider clock,
    ILogger<LogoVisitor> logger)
{
    private const int ReadBufferSize = 188 * 348;

    public async Task<LogoVisitResult> VisitAsync(BroadcastStream stream, CancellationToken abort)
    {
        ArgumentNullException.ThrowIfNull(stream);

        SessionId sessionId = SessionId.Parse($"logo-{Guid.NewGuid():n}");
        TuneParams tune = stream.Tuning.Typed();
        DriverCall<SessionSnapshot> start = await driver.StartSessionAsync(
            new StartSessionRequest
            {
                SessionId = sessionId,
                Purpose = SessionPurpose.Logo,
                Tuning = tune.ToLegacyRequest(),
                Tune = tune,
            },
            abort);

        if (!start.TryGetValue(out SessionSnapshot? session))
        {
            return LogoVisitResult.NothingCameOfIt(
                Refused(start.Problem),
                start.Outcome is DriverCallOutcome.Unreachable ? VisitEnding.DriverUnreachable : VisitEnding.SessionRefused,
                Said(start, "the driver described no session"),
                start.Cause) with
            {
                WorthWaitingOut = SessionRefusalReading.IsWorthWaitingOut(start.Problem),
            };
        }

        LogoVisitResult? visit = null;

        try
        {
            visit = session.State is SessionState.Failed
                ? LogoVisitResult.NothingCameOfIt(
                    LogoVisitOutcome.NoLock,
                    VisitEnding.TuneFailed,
                    session.FailureCause ?? session.FirstFault ?? "the driver could not tune this channel")
                : await ReadAsync(stream, session.SessionId, abort);

            return visit;
        }
        finally
        {
            DriverCall<SessionSnapshot> stopped = await driver.StopSessionAsync(
                session.SessionId,
                "the logo sweep moves on",
                CancellationToken.None);

            SessionStopTelling.TellIfNotReached(
                logger,
                stopped,
                "logo",
                session.SessionId,
                visit?.Ending is VisitEnding.StreamBroke);
        }
    }

    private static LogoVisitOutcome Refused(DriverProblem? problem)
        => problem?.Title == SessionRefusalTitles.NoLock ? LogoVisitOutcome.NoLock : LogoVisitOutcome.Interrupted;

    private async Task<LogoVisitResult> ReadAsync(
        BroadcastStream stream,
        SessionId sessionId,
        CancellationToken abort)
    {
        DriverCall<Stream> opened = await driver.OpenSessionStreamAsync(
            sessionId,
            DriverEndpoints.SurveySubscriber,
            abort);

        if (!opened.TryGetValue(out Stream? carrying))
        {
            return LogoVisitResult.NothingCameOfIt(
                LogoVisitOutcome.Interrupted,
                VisitEnding.StreamNotOpened,
                Said(opened, "the driver opened no stream"),
                opened.Cause);
        }

        var harvest = new LogoHarvest();
        byte[] buffer = ArrayPool<byte>.Shared.Rent(ReadBufferSize);
        bool interrupted = false;
        string? reason = null;
        VisitEnding ending = VisitEnding.Unsaid;
        Exception? broke = null;
        using CancellationTokenSource reading = CancellationTokenSource.CreateLinkedTokenSource(abort);
        using ITimer deadline = clock.CreateTimer(
            _ => Stop(reading),
            null,
            settings.LongestVisit,
            Timeout.InfiniteTimeSpan);

        try
        {
            await using Stream held = carrying;

            while (!harvest.ThereIsNothingLeftToWaitFor(stream.Services))
            {
                int got = await held.ReadAsync(buffer.AsMemory(0, ReadBufferSize), reading.Token);

                if (got == 0)
                {
                    break;
                }

                harvest.Push(buffer.AsSpan(0, got));
            }
        }
        catch (OperationCanceledException) when (abort.IsCancellationRequested)
        {
            interrupted = true;
            reason = "the sweep was called off while the stream was read";
            ending = VisitEnding.CalledOff;
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException failure)
        {
            interrupted = true;
            reason = "the stream broke off while it was read";
            ending = VisitEnding.StreamBroke;
            broke = failure;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return new LogoVisitResult(LogoVisit.OutcomeOf(interrupted, harvest.Logos.Count), harvest.Logos, harvest.Links)
        {
            Ending = ending,
            Reason = reason,
            Cause = broke,
        };
    }

    private static string Said<T>(DriverCall<T> call, string otherwise)
    {
        if (call.Problem is { } problem)
        {
            return problem.Problems.Count > 0 ? $"{problem.Title}: {string.Join(" ", problem.Problems)}" : problem.Title;
        }

        return call.Failure ?? otherwise;
    }

    private static void Stop(CancellationTokenSource reading)
    {
        try
        {
            reading.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
