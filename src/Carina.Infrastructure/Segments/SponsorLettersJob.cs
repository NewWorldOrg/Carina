using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed record SponsorLettersLook(SpareTimeVerdict Verdict, RecordingId? Recording = null, int Seen = 0, bool Finished = false);

public sealed class SponsorLettersJob(
    IServiceScopeFactory scopes,
    ISponsorLettersReader reader,
    LowestPriorityScheduler lowest,
    IOutputRootMounts mounts,
    BoundedDiskReads reads,
    SponsorLettersSettings settings,
    TimeProvider clock,
    ILogger<SponsorLettersJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A look for the letters of sponsors");

    private readonly SpareTimeTurn turn = new(scopes, settings.WhileReading, clock);

    private readonly HashSet<RecordingId> passedOver = [];

    private readonly Dictionary<RecordingId, Failures> failures = [];

    public IReadOnlyCollection<RecordingId> PassedOver => [.. passedOver];

    public async Task<SponsorLettersLook> LookAsync(CancellationToken cancellationToken)
    {
        SpareTimeVerdict verdict = await turn.JudgeAsync(cancellationToken);

        if (verdict is not SpareTimeVerdict.Spare)
        {
            return new SponsorLettersLook(verdict);
        }

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        if (await NextAsync(scope.ServiceProvider, cancellationToken) is not { } next)
        {
            return new SponsorLettersLook(verdict);
        }

        using HeldSource reading = next.Held;

        return await PlacesAsync(scope.ServiceProvider, next.Record, cancellationToken) is { } places
            ? await ReadAsync(scope.ServiceProvider.GetRequiredService<ISponsorSightingRepository>(), next, places, cancellationToken)
            : new SponsorLettersLook(verdict, next.Record.RecordingId);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstLook;

        while (await WaitAsync(waiting, stoppingToken))
        {
            SponsorLettersLook? look = null;

            await rounds.RunAsync(async () => look = await LookAsync(stoppingToken), stoppingToken);
            waiting = look?.Recording is null ? settings.BetweenLooks : settings.AfterARecording;
        }
    }

    private async Task<Awaited?> NextAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        ISightingWorklist worklist = services.GetRequiredService<ISightingWorklist>();
        int looked = 0;

        while (true)
        {
            IReadOnlyList<AwaitedSighting> page = await worklist.AwaitingAsync(SponsorLetters.Version, PassedOver, failures.Keys, looked, settings.AtMostALook, cancellationToken);
            Awaited? found = await FirstWithinAsync(page, cancellationToken);

            if (found is not null || page.Count < settings.AtMostALook)
            {
                return found;
            }

            looked += page.Count;
        }
    }

    private async Task<Awaited?> FirstWithinAsync(IReadOnlyList<AwaitedSighting> page, CancellationToken cancellationToken)
    {
        foreach (AwaitedSighting awaited in page)
        {
            if (await HeldSource.OfAsync(mounts, reads, awaited.Recording, cancellationToken) is { } held)
            {
                return new Awaited(awaited.Record, awaited.DetectedAt, held.Path, held);
            }
        }

        return null;
    }

    private async Task<IReadOnlyList<PlaceToSee>?> PlacesAsync(IServiceProvider services, LearningExtraction record, CancellationToken cancellationToken)
    {
        try
        {
            DetectionInputs inputs = await services.GetRequiredService<SegmentDetecting>().GatherAsync(record, cancellationToken);

            return await lowest.Run(() => RuledRecording.Of(inputs.Evidence, inputs.Context).Adverts.PlacesToSee, cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            PassOver(record.RecordingId, failure);

            return null;
        }
    }

    private async Task<SponsorLettersLook> ReadAsync(
        ISponsorSightingRepository sightings,
        Awaited next,
        IReadOnlyList<PlaceToSee> places,
        CancellationToken cancellationToken)
    {
        RecordingId id = next.Record.RecordingId;
        IReadOnlyList<SponsorSighting> kept = await sightings.ListAsync(id, cancellationToken);
        SponsorSighting[] known = [.. kept.Where(seen => seen.ReaderVersion is SponsorLetters.Version)];
        List<SponsorSighting> now = [];

        foreach (PlaceToSee place in places.Where(place => !known.Any(seen => seen.Place.Is(place)) && !HasFailed(id, place)))
        {
            (SpareTimeVerdict verdict, SponsorLettersRead? read) = await turn.TakeAsync(stopping => ReadAsync(PicturesToRead.Of(next.Source, next.Record.Programme, place), stopping), cancellationToken);

            if (read is null)
            {
                return new SponsorLettersLook(verdict, null, now.Count);
            }

            if (read.AreShown is not { } shown)
            {
                Fail(id, place, read);

                continue;
            }

            SponsorSighting sighting = SponsorSighting.Of(id, place, SponsorLetters.Version, shown, Now());

            await sightings.KeepAsync(sighting, cancellationToken);
            now.Add(sighting);
        }

        int failed = places.Count(place => HasFailed(id, place));

        await sightings.FinishAsync(RecordingSighting.Finished(id, next.DetectedAt, [.. kept, .. now], failed, Now()), cancellationToken);
        Tell(id, places.Count, now, failed);

        return new SponsorLettersLook(SpareTimeVerdict.Spare, id, now.Count, true);
    }

    private async Task<SponsorLettersRead> ReadAsync(PicturesToRead asked, CancellationToken cancellationToken)
    {
        try
        {
            return await reader.ReadAsync(asked, cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            return SponsorLettersRead.Failed("the reading broke off", failure);
        }
    }

    private bool HasFailed(RecordingId id, PlaceToSee place) => failures.TryGetValue(id, out Failures? failed) && failed.Places.Exists(other => other.Is(place));

    private void Fail(RecordingId id, PlaceToSee place, SponsorLettersRead read)
    {
        if (!failures.TryGetValue(id, out Failures? failed))
        {
            failures[id] = failed = new Failures(read);
        }

        failed.Places.Add(new SeenPlace(place.Starts, place.Ends, false));
    }

    private void Tell(RecordingId id, int places, IReadOnlyCollection<SponsorSighting> now, int failed)
    {
        if (failures.TryGetValue(id, out Failures? untold) && !untold.IsTold)
        {
            untold.IsTold = true;
            logger.Log(
                untold.First.Cause is null ? LogLevel.Warning : LogLevel.Error,
                untold.First.Cause,
                "The adverts of recording {Recording} were looked at for the letters of its sponsors but for {Failed} of {Places} place(s), which are tried once more when the app has started again. The first failed because: {Reason}",
                id.Wire,
                failed,
                places,
                untold.First.Fault);

            return;
        }

        if (now.Count > 0)
        {
            logger.LogInformation(
                "The adverts of recording {Recording} were looked at for the letters of its sponsors: {Places} place(s), {Seen} of them now, {Shown} showing them.",
                id.Wire,
                places,
                now.Count,
                now.Count(sighting => sighting.ShowsSponsors));
        }
    }

    private void PassOver(RecordingId id, Exception failure)
    {
        passedOver.Add(id);
        logger.LogError(
            failure,
            "The places to look at in recording {Recording} could not be chosen; it is passed over until the app starts again.",
            id.Wire);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private async Task<bool> WaitAsync(TimeSpan waiting, CancellationToken stoppingToken)
    {
        await Task.Delay(waiting, clock, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        return !stoppingToken.IsCancellationRequested;
    }

    private sealed record Awaited(LearningExtraction Record, DateTime DetectedAt, string Source, HeldSource Held);

    private sealed class Failures(SponsorLettersRead first)
    {
        public SponsorLettersRead First { get; } = first;

        public List<SeenPlace> Places { get; } = [];

        public bool IsTold { get; set; }
    }
}
