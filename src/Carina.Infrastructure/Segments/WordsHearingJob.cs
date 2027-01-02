using System.Collections.Concurrent;

using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed record WordsHearingLook(SpareTimeVerdict Verdict, RecordingId? Recording = null, int Heard = 0, bool Finished = false);

public sealed class WordsHearingJob(
    IServiceScopeFactory scopes,
    IWordsListener listener,
    SpeechModels models,
    ISpeechModelStandings standings,
    LowestPriorityScheduler lowest,
    IOutputRootMounts mounts,
    BoundedDiskReads reads,
    WordsHearingSettings settings,
    TimeProvider clock,
    ILogger<WordsHearingJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A look for the words around adverts");

    private readonly SpareTimeTurn turn = new(scopes, settings.WhileHearing, clock);

    private readonly ConcurrentDictionary<RecordingId, bool> passedOver = [];

    private readonly Dictionary<RecordingId, Failures> failures = [];

    private SpeechModelId? hearingWith;

    public IReadOnlyCollection<RecordingId> PassedOver => [.. passedOver.Keys];

    public static string? SourceOf(IOutputRootMounts mounts, OutputRoot root, RecordingFileName file)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(file);

        return mounts.WhereIs(root) is { } mounted
               && Path.Combine(mounted, file.Value) is { } source
               && File.Exists(source)
            ? source
            : null;
    }

    public async Task<WordsHearingLook> LookAsync(CancellationToken cancellationToken)
    {
        SpareTimeVerdict verdict = await turn.JudgeAsync(cancellationToken);

        if (verdict is not SpareTimeVerdict.Spare || standings.InUse is not { } inUse)
        {
            return new WordsHearingLook(verdict);
        }

        HearWith(inUse.Model);

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        if (await NextAsync(scope.ServiceProvider, inUse, cancellationToken) is not { } next)
        {
            return new WordsHearingLook(verdict);
        }

        using HeldSource reading = next.Held;

        return await PlacesAsync(scope.ServiceProvider, next.Record, cancellationToken) is { } places
            ? await HearAsync(scope.ServiceProvider.GetRequiredService<IHeardWordsRepository>(), inUse.Model, next, places, cancellationToken)
            : new WordsHearingLook(verdict, next.Record.RecordingId);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstLook;

        while (models.Offered.Count > 0 && listener.IsReady && await WaitAsync(waiting, stoppingToken))
        {
            WordsHearingLook? look = null;

            await rounds.RunAsync(async () => look = await LookAsync(stoppingToken), stoppingToken);
            waiting = look?.Recording is null ? settings.BetweenLooks : settings.AfterARecording;
        }

        if (!stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation(
                "The words around adverts are not heard, because {Programme} is not on this machine; adverts are detected without them.",
                settings.Programme);
        }
    }

    private void HearWith(SpeechModel model)
    {
        if (!model.Id.Equals(hearingWith))
        {
            failures.Clear();
            hearingWith = model.Id;
        }
    }

    private bool IsStillInUse(SpeechModel model) => model.Id.Equals(standings.InUse?.Model.Id);

    private async Task<Awaited?> NextAsync(IServiceProvider services, SpeechModelInUse inUse, CancellationToken cancellationToken)
    {
        IHearingWorklist worklist = services.GetRequiredService<IHearingWorklist>();
        int looked = 0;

        while (true)
        {
            IReadOnlyList<AwaitedHearing> page = await worklist.AwaitingAsync(inUse, PassedOver, failures.Keys, looked, settings.AtMostALook, cancellationToken);
            Awaited? found = await FirstWithinAsync(page, cancellationToken);

            if (found is not null || page.Count < settings.AtMostALook)
            {
                return found;
            }

            looked += page.Count;
        }
    }

    private async Task<Awaited?> FirstWithinAsync(IReadOnlyList<AwaitedHearing> page, CancellationToken cancellationToken)
    {
        foreach (AwaitedHearing awaited in page)
        {
            if (await HeldSource.OfAsync(mounts, reads, awaited.Recording, cancellationToken) is { } held)
            {
                return new Awaited(awaited.Record, awaited.DetectedAt, held.Path, held);
            }
        }

        return null;
    }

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
        SpeechModel model,
        Awaited next,
        IReadOnlyList<PlaceToHear> places,
        CancellationToken cancellationToken)
    {
        RecordingId id = next.Record.RecordingId;
        IReadOnlyList<HeardWords> before = await words.ListAsync(id, cancellationToken);
        HeardWords[] kept = [.. before.Where(heard => heard.Model == model.Name)];
        List<HeardWords> now = [];

        foreach (PlaceToHear place in places.Where(place => !kept.Any(heard => heard.Place.Is(place)) && !HasFailed(id, place)))
        {
            if (!IsStillInUse(model))
            {
                break;
            }

            (SpareTimeVerdict verdict, WordsListened? listened) = await turn.TakeAsync(stopping => ListenAsync(model, WordsToHear.Of(next.Source, next.Record.Programme, place), stopping), cancellationToken);

            if (listened is null || (listened.Text is null && !(listener.IsReady && IsStillInUse(model))))
            {
                return new WordsHearingLook(verdict, null, now.Count);
            }

            if (listened.Text is not { } text)
            {
                Fail(id, place, listened);

                continue;
            }

            HeardWords heard = HeardWords.Of(id, place, model.Name, text, Now());

            await words.KeepAsync(heard, cancellationToken);
            now.Add(heard);
        }

        if (!IsStillInUse(model))
        {
            return new WordsHearingLook(SpareTimeVerdict.Spare, null, now.Count);
        }

        int failed = places.Count(place => HasFailed(id, place));

        await words.FinishAsync(
            RecordingHearing.Finished(id, next.DetectedAt, model.Name, [.. before, .. now], failed, Now(), await words.FindHearingAsync(id, cancellationToken)),
            cancellationToken);
        Tell(id, places.Count, now.Count, failed);

        return new WordsHearingLook(SpareTimeVerdict.Spare, id, now.Count, true);
    }

    private async Task<WordsListened> ListenAsync(SpeechModel model, WordsToHear asked, CancellationToken cancellationToken)
    {
        try
        {
            return await listener.ListenAsync(model, asked, cancellationToken);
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
        passedOver[id] = true;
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

    private sealed record Awaited(LearningExtraction Record, DateTime DetectedAt, string Source, HeldSource Held);

    private sealed class Failures(WordsListened first)
    {
        public WordsListened First { get; } = first;

        public List<HeardPlace> Places { get; } = [];

        public bool IsTold { get; set; }
    }
}
