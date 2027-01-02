using Carina.Domain.Segments;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed class SpeechModelJob(
    IServiceScopeFactory scopes,
    SpeechModels models,
    SpeechModelFolder folder,
    SpeechModelFetcher fetcher,
    SpeechModelBoard board,
    ChosenAtOnce told,
    IFreeSpaceReader space,
    SpeechModelDownloadSettings settings,
    TimeProvider clock,
    ILogger<SpeechModelJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A look at the files of the speech model");

    private DateTimeOffset? notBefore;

    private SpeechModelFailure? lastFailure;

    public async Task<bool> LookAsync(CancellationToken cancellationToken)
    {
        if (told.TryTake())
        {
            Forget();
        }

        SpeechModel chosen = await ChosenAsync(cancellationToken);

        if (board.Choose(chosen))
        {
            Forget();
        }

        foreach (SpeechModelFile file in models.Offered.SelectMany(model => model.Files))
        {
            folder.DropPart(file);
        }

        await folder.CheckAsync(chosen, cancellationToken);

        if (folder.StandingOf(chosen) is SpeechModelFiles.Checked)
        {
            board.End();
            Forget();

            return await LetTheOthersGoAsync(chosen, cancellationToken);
        }

        foreach (SpeechModel other in OthersThan(chosen))
        {
            await folder.CheckAsync(other, cancellationToken);
        }

        return !(notBefore > clock.GetUtcNow()) && await TakeAsync(chosen, cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (models.Offered.Count is 0)
        {
            return;
        }

        TimeSpan waiting = settings.BeforeFirstLook;

        while (await WaitAsync(waiting, stoppingToken))
        {
            bool isAnotherChosen = false;

            await rounds.RunAsync(async () => isAnotherChosen = await LookAsync(stoppingToken), stoppingToken);
            waiting = isAnotherChosen ? TimeSpan.Zero : settings.BetweenLooks;
        }
    }

    private async Task<bool> TakeAsync(SpeechModel chosen, CancellationToken cancellationToken)
    {
        SpeechModelSetback? setback = null;

        try
        {
            SpeechModelFetched? fetched = WhyNotStarted(chosen) ?? await DownloadAsync(chosen, cancellationToken);

            if (fetched is null)
            {
                return true;
            }

            if (fetched.Failure is { } failure)
            {
                setback = new SpeechModelSetback(failure, fetched.Short);
                PutOff(chosen, failure, fetched);

                return false;
            }
        }
        finally
        {
            board.End(setback);
        }

        Forget();
        logger.LogInformation("The speech model {Model} was downloaded, and hears from now on.", chosen.Id.Value);

        return await LetTheOthersGoAsync(chosen, cancellationToken);
    }

    private SpeechModelFetched? WhyNotStarted(SpeechModel chosen)
    {
        long unwritten = chosen.Bytes - BytesOf(chosen);

        if ((folder.Make() ?? folder.MakeWayFor(chosen)) is { } refused)
        {
            return refused with { Short = LackingWhen(refused, unwritten) };
        }

        return space.FreeBytes(folder.Path) is { } free && unwritten + settings.SpaceToSpare - free is > 0 and long lacking
            ? new SpeechModelFetched(SpeechModelFailure.NoSpace, "the disk has too little room", Short: lacking)
            : null;
    }

    private async Task<SpeechModelFetched?> DownloadAsync(SpeechModel chosen, CancellationToken cancellationToken)
    {
        logger.LogInformation("The speech model {Model} is being downloaded.", chosen.Id.Value);
        board.Receive(BytesOf(chosen));

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<SpeechModelFetched> fetching = FetchAsync(chosen, stop.Token);
        Task<bool> choosing = IsAnotherChosenAsync(chosen, stop.Token, cancellationToken);

        await Task.WhenAny(fetching, choosing);
        await stop.CancelAsync();
        await Task.WhenAll(fetching, choosing).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        cancellationToken.ThrowIfCancellationRequested();

        return !choosing.IsCanceled && await choosing ? null : await fetching;
    }

    private async Task<SpeechModelFetched> FetchAsync(SpeechModel chosen, CancellationToken cancellationToken)
    {
        foreach (SpeechModelFile file in chosen.Files.Where(file => folder.StandingOf(file) is not SpeechModelFiles.Checked))
        {
            SpeechModelFetched fetched = await FetchAsync(chosen, file, cancellationToken);

            if (fetched.Failure is not null)
            {
                return fetched;
            }
        }

        return SpeechModelFetched.Whole;
    }

    private async Task<SpeechModelFetched> FetchAsync(SpeechModel chosen, SpeechModelFile file, CancellationToken cancellationToken)
    {
        long before = BytesOf(chosen);
        long received = before;

        try
        {
            SpeechModelFetched fetched = await fetcher.FetchAsync(
                file,
                folder.PartOf(file),
                came =>
                {
                    received = before + came;
                    board.Receive(received);
                },
                cancellationToken);

            if (fetched.Failure is null)
            {
                fetched = folder.Put(file);
            }

            return fetched with { Short = LackingWhen(fetched, chosen.Bytes - received) };
        }
        finally
        {
            folder.DropPart(file);
        }
    }

    private long? LackingWhen(SpeechModelFetched fetched, long unwritten)
        => fetched.Failure is SpeechModelFailure.NoSpace
            ? Math.Max(1, unwritten + settings.SpaceToSpare - (space.FreeBytes(folder.Path) ?? 0))
            : null;

    private async Task<bool> IsAnotherChosenAsync(SpeechModel chosen, CancellationToken waiting, CancellationToken reading)
    {
        while (true)
        {
            await told.WaitAsync(waiting);
            told.TryTake();

            if (!(await ChosenAsync(reading)).Id.Equals(chosen.Id))
            {
                return true;
            }
        }
    }

    private async Task<bool> LetTheOthersGoAsync(SpeechModel chosen, CancellationToken cancellationToken)
    {
        if (!(await ChosenAsync(cancellationToken)).Id.Equals(chosen.Id))
        {
            return true;
        }

        foreach (SpeechModel other in OthersThan(chosen))
        {
            folder.Delete(other);
        }

        return false;
    }

    private void PutOff(SpeechModel chosen, SpeechModelFailure failure, SpeechModelFetched fetched)
    {
        TimeSpan waiting = settings.After(failure);

        notBefore = clock.GetUtcNow() + waiting;
        logger.Log(
            failure == lastFailure ? LogLevel.Debug : LogLevel.Warning,
            fetched.Cause,
            "The speech model {Model} could not be downloaded, because {Reason}; it is tried again in {Hours:0} hour(s), or as soon as it is chosen again.",
            chosen.Id.Value,
            fetched.Reason,
            waiting.TotalHours);
        lastFailure = failure;
    }

    private void Forget()
    {
        notBefore = null;
        lastFailure = null;
    }

    private IEnumerable<SpeechModel> OthersThan(SpeechModel chosen) => models.Offered.Where(model => !model.Id.Equals(chosen.Id));

    private long BytesOf(SpeechModel model) => model.Files.Where(file => folder.StandingOf(file) is SpeechModelFiles.Checked).Sum(file => file.Bytes);

    private async Task<SpeechModel> ChosenAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();

        return models.Chosen((await scope.ServiceProvider.GetRequiredService<ISegmentSettingsRepository>().ReadAsync(cancellationToken))?.SpeechModel);
    }

    private async Task<bool> WaitAsync(TimeSpan waiting, CancellationToken stoppingToken)
    {
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        Task elapsed = Task.Delay(waiting, clock, either.Token);
        Task chosen = told.WaitAsync(either.Token);

        await Task.WhenAny(elapsed, chosen);
        await either.CancelAsync();
        await Task.WhenAll(elapsed, chosen).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        return !stoppingToken.IsCancellationRequested;
    }
}
