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
        if (!listener.IsReady)
        {
            logger.LogInformation(
                "The words around adverts are not heard, because {Programme} or its model {Model} is not on this machine; adverts are detected without them.",
                settings.Programme,
                settings.Model);

            return;
        }

        TimeSpan waiting = settings.BeforeFirstLook;

        while (await WaitAsync(waiting, stoppingToken))
        {
            WordsHearingLook? look = null;

            await rounds.RunAsync(async () => look = await LookAsync(stoppingToken), stoppingToken);
            waiting = look?.Recording is null ? settings.BetweenLooks : settings.AfterARecording;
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
            IReadOnlyList<AwaitedHearing> page = await worklist.AwaitingAsync(settings.ModelName, PassedOver, looked, settings.AtMostALook, cancellationToken);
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
            ? new Awaited(awaited.Record, source)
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
            PassOver(record.RecordingId, WordsListened.Failed("the places to hear could not be chosen", failure));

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

        foreach (PlaceToHear place in places.Where(place => !kept.Any(heard => heard.Place.Is(place))))
        {
            (SpareTimeVerdict verdict, WordsListened? listened) = await ListenWhileSpareAsync(WordsToHear.Of(next.Source, next.Record.Programme, place), cancellationToken);

            if (listened?.Text is not { } text)
            {
                PassOver(id, listened);

                return new WordsHearingLook(verdict, listened is null ? null : id, now.Count);
            }

            HeardWords heard = HeardWords.Of(id, place, settings.ModelName, text, Now());

            await words.KeepAsync(heard, cancellationToken);
            now.Add(heard);
        }

        await words.FinishAsync(
            RecordingHearing.Finished(id, settings.ModelName, [.. kept, .. now], now.Exists(heard => heard.Place.HasWords), Now()),
            cancellationToken);
        logger.LogInformation(
            "The words around the adverts of recording {Recording} were heard: {Places} place(s), {Heard} of them now.",
            id.Wire,
            places.Count,
            now.Count);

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

    private void PassOver(RecordingId id, WordsListened? listened)
    {
        if (listened is null)
        {
            return;
        }

        passedOver.Add(id);
        logger.Log(
            listened.Cause is null ? LogLevel.Warning : LogLevel.Error,
            listened.Cause,
            "The words around the adverts of recording {Recording} could not be heard; it is passed over until the app starts again: {Reason}",
            id.Wire,
            listened.Fault);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private async Task<bool> WaitAsync(TimeSpan waiting, CancellationToken stoppingToken)
    {
        await Task.Delay(waiting, clock, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        return !stoppingToken.IsCancellationRequested;
    }

    private sealed record Awaited(LearningExtraction Record, string Source);
}
