using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed record WordsHearingLook(SpareTimeVerdict Verdict, RecordingId? Recording = null, int Heard = 0, bool Finished = false);

public sealed class WordsHearingJob(
    IServiceScopeFactory scopes,
    IWordsListener listener,
    LowestPriorityScheduler lowest,
    IntegritySettings mounts,
    WordsHearingSettings settings,
    TimeProvider clock,
    ILogger<WordsHearingJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A look for the words around adverts");

    private readonly HashSet<RecordingId> passedOver = [];

    private readonly Dictionary<RecordingId, Failures> failures = [];

    public IReadOnlyCollection<RecordingId> PassedOver => [.. passedOver];

    public async Task<WordsHearingLook> LookAsync(CancellationToken cancellationToken)
    {
        SpareTimeVerdict verdict = await JudgeAsync(cancellationToken);

        if (verdict is not SpareTimeVerdict.Spare)
        {
            return new WordsHearingLook(verdict);
        }

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        if (await NextAsync(scope.ServiceProvider, cancellationToken) is not { } next)
        {
            return new WordsHearingLook(verdict);
        }

        return await PlacesAsync(scope.ServiceProvider, next.Record, cancellationToken) is { } places
            ? await HearAsync(scope.ServiceProvider.GetRequiredService<IHeardWordsRepository>(), next, places, cancellationToken)
            : new WordsHearingLook(verdict, next.Record.RecordingId);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstLook;

        while (listener.IsReady && await WaitAsync(waiting, stoppingToken))
        {
            WordsHearingLook? look = null;

            await rounds.RunAsync(async () => look = await LookAsync(stoppingToken), stoppingToken);
            waiting = look?.Recording is null ? settings.BetweenLooks : settings.AfterARecording;
        }

        if (!stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation(
                "The words around adverts are not heard, because {Programme} or its model {Model} is not on this machine; adverts are detected without them.",
                settings.Programme,
                settings.Model);
        }
    }

    private async Task<SpareTimeVerdict> JudgeAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        DateTime now = Now();

        return SpareTime.Judge(await scope.ServiceProvider.GetRequiredService<IOccupancyReader>().ReadAsync(now, cancellationToken), now);
    }

    private async Task<Awaited?> NextAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        IHearingWorklist worklist = services.GetRequiredService<IHearingWorklist>();
        int looked = 0;

        while (true)
        {
            IReadOnlyList<AwaitedHearing> page = await worklist.AwaitingAsync(settings.ModelName, PassedOver, failures.Keys, looked, settings.AtMostALook, cancellationToken);
            Awaited? found = page.Select(Within).FirstOrDefault(next => next is not null);

            if (found is not null || page.Count < settings.AtMostALook)
            {
                return found;
            }

            looked += page.Count;
        }
    }

    private Awaited? Within(AwaitedHearing awaited)
        => mounts.OutputRoots.FirstOrDefault(mounted => mounted.Root.Equals(awaited.Recording.OutputRoot)) is { } mounted
           && Path.Combine(mounted.Path, awaited.Recording.FileName.Value) is { } source
           && File.Exists(source)
            ? new Awaited(awaited.Record, awaited.DetectedAt, source)
            : null;

    private async Task<IReadOnlyList<PlaceToHear>?> PlacesAsync(IServiceProvider services, LearningExtraction record, CancellationToken cancellationToken)
    {
        try
        {
            DetectionInputs inputs = await services.GetRequiredService<SegmentDetecting>().GatherAsync(record, cancellationToken);

            return await lowest.Run(() => RuledRecording.Of(inputs.Evidence, inputs.Context).Adverts.PlacesToHear, cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            PassOver(record.RecordingId, failure);

            return null;
        }
    }

    private async Task<WordsHearingLook> HearAsync(
        IHeardWordsRepository words,
        Awaited next,
        IReadOnlyList<PlaceToHear> places,
        CancellationToken cancellationToken)
    {
        RecordingId id = next.Record.RecordingId;
        HeardWords[] kept = [.. (await words.ListAsync(id, cancellationToken)).Where(heard => heard.Model == settings.ModelName)];
        List<HeardWords> now = [];

        foreach (PlaceToHear place in places.Where(place => !kept.Any(heard => heard.Place.Is(place)) && !HasFailed(id, place)))
        {
            (SpareTimeVerdict verdict, WordsListened? listened) = await ListenWhileSpareAsync(WordsToHear.Of(next.Source, next.Record.Programme, place), cancellationToken);

            if (listened is null || (listened.Text is null && !listener.IsReady))
            {
                return new WordsHearingLook(verdict, null, now.Count);
            }

            if (listened.Text is not { } text)
            {
                Fail(id, place, listened);

                continue;
            }

            HeardWords heard = HeardWords.Of(id, place, settings.ModelName, text, Now());

            await words.KeepAsync(heard, cancellationToken);
            now.Add(heard);
        }

        int failed = places.Count(place => HasFailed(id, place));

        await words.FinishAsync(
            RecordingHearing.Finished(id, next.DetectedAt, settings.ModelName, [.. kept, .. now], now.Exists(heard => heard.Place.HasWords), failed, Now()),
            cancellationToken);
        Tell(id, places.Count, now.Count, failed);

        return new WordsHearingLook(SpareTimeVerdict.Spare, id, now.Count, true);
    }

    private async Task<(SpareTimeVerdict Verdict, WordsListened? Listened)> ListenWhileSpareAsync(WordsToHear asked, CancellationToken cancellationToken)
    {
        SpareTimeVerdict verdict = await JudgeAsync(cancellationToken);

        if (verdict is not SpareTimeVerdict.Spare)
        {
            return (verdict, null);
        }

        using CancellationTokenSource stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<WordsListened> listening = ListenAsync(asked, stopping.Token);

        try
        {
            return await WatchAsync(listening, cancellationToken);
        }
        finally
        {
            await stopping.CancelAsync();
            await ((Task)listening).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task<(SpareTimeVerdict Verdict, WordsListened? Listened)> WatchAsync(Task<WordsListened> listening, CancellationToken cancellationToken)
    {
        while (await Task.WhenAny(listening, Task.Delay(settings.WhileHearing, clock, cancellationToken)) != listening)
        {
            SpareTimeVerdict verdict = await JudgeAsync(cancellationToken);

            if (verdict is SpareTimeVerdict.Recording or SpareTimeVerdict.Watching)
            {
                return (verdict, null);
            }
        }

        return (SpareTimeVerdict.Spare, await listening);
    }

    private async Task<WordsListened> ListenAsync(WordsToHear asked, CancellationToken cancellationToken)
    {
        try
        {
            return await listener.ListenAsync(asked, cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            return WordsListened.Failed("the listening broke off", failure);
        }
    }

    private bool HasFailed(RecordingId id, PlaceToHear place) => failures.TryGetValue(id, out Failures? failed) && failed.Places.Exists(other => other.Is(place));

    private void Fail(RecordingId id, PlaceToHear place, WordsListened listened)
    {
        if (!failures.TryGetValue(id, out Failures? failed))
        {
            failures[id] = failed = new Failures(listened);
        }

        failed.Places.Add(new HeardPlace(place.Starts, place.Ends, string.Empty));
    }

    private void Tell(RecordingId id, int places, int heard, int failed)
    {
        if (failures.TryGetValue(id, out Failures? untold) && !untold.IsTold)
        {
            untold.IsTold = true;
            logger.Log(
                untold.First.Cause is null ? LogLevel.Warning : LogLevel.Error,
                untold.First.Cause,
                "The words around the adverts of recording {Recording} were heard but for {Failed} of {Places} place(s), which are tried once more when the app has started again. The first failed because: {Reason}",
                id.Wire,
                failed,
                places,
                untold.First.Fault);

            return;
        }

        if (heard > 0)
        {
            logger.LogInformation(
                "The words around the adverts of recording {Recording} were heard: {Places} place(s), {Heard} of them now.",
                id.Wire,
                places,
                heard);
        }
    }

    private void PassOver(RecordingId id, Exception failure)
    {
        passedOver.Add(id);
        logger.LogError(
            failure,
            "The places to hear in recording {Recording} could not be chosen; it is passed over until the app starts again.",
            id.Wire);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private async Task<bool> WaitAsync(TimeSpan waiting, CancellationToken stoppingToken)
    {
        await Task.Delay(waiting, clock, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        return !stoppingToken.IsCancellationRequested;
    }

    private sealed record Awaited(LearningExtraction Record, DateTime DetectedAt, string Source);

    private sealed class Failures(WordsListened first)
    {
        public WordsListened First { get; } = first;

        public List<HeardPlace> Places { get; } = [];

        public bool IsTold { get; set; }
    }
}
