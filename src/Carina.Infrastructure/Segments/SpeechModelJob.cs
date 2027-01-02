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
    private readonly JobRounds rounds = new(logger, clock, "A look at the files of the speech models");

    public async Task<bool> LookAsync(CancellationToken cancellationToken)
    {
        foreach (SpeechModelFile file in models.Offered.SelectMany(model => model.Files))
        {
            folder.DropPart(file);
        }

        await TakeStockAsync(cancellationToken);

        if (board.Next() is not { } download)
        {
            return false;
        }

        await DownloadAsync(download, cancellationToken);

        return true;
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
            bool mayBeMore = false;

            await rounds.RunAsync(async () => mayBeMore = await LookAsync(stoppingToken), stoppingToken);
            waiting = mayBeMore ? TimeSpan.Zero : settings.BetweenLooks;
        }
    }

    private async Task TakeStockAsync(CancellationToken cancellationToken)
    {
        told.TryTake();

        SpeechModel chosen = await ChosenAsync(cancellationToken);

        board.Choose(chosen);

        foreach (SpeechModel model in models.Offered.OrderByDescending(model => model == chosen).Where(model => !board.IsBeingDownloaded(model)))
        {
            await folder.CheckAsync(model, cancellationToken);
        }

        board.TakeStock(clock.GetUtcNow());
    }

    private async Task DownloadAsync(SpeechModelDownload download, CancellationToken cancellationToken)
    {
        SpeechModelFetched? fetched = null;

        try
        {
            fetched = WhyNotStarted(download.Model) ?? await FetchAsync(download, cancellationToken);
        }
        finally
        {
            End(download, fetched);
        }
    }

    private void End(SpeechModelDownload download, SpeechModelFetched? fetched)
    {
        SpeechModelPutOff? putOff = fetched?.Failure is { } failure
            ? new SpeechModelPutOff(new SpeechModelSetback(failure, fetched.Short), clock.GetUtcNow() + settings.After(failure))
            : null;
        bool isNews = board.End(download, putOff);

        if (fetched is null || download.IsCalledOff)
        {
            return;
        }

        if (putOff is null)
        {
            logger.LogInformation("The speech model {Model} was downloaded.", download.Model.Id.Value);

            return;
        }

        logger.Log(
            isNews ? LogLevel.Warning : LogLevel.Debug,
            fetched.Cause,
            "The speech model {Model} could not be downloaded, because {Reason}; it is tried again once it is asked for, and by itself in {Hours:0} hour(s) while it is the one chosen.",
            download.Model.Id.Value,
            fetched.Reason,
            settings.After(putOff.Setback.Failure).TotalHours);
    }

    private SpeechModelFetched? WhyNotStarted(SpeechModel model)
    {
        long unwritten = model.Bytes - BytesOf(model);

        if ((folder.Make() ?? folder.MakeWayFor(model)) is { } refused)
        {
            return refused with { Short = LackingWhen(refused, unwritten) };
        }

        return space.FreeBytes(folder.Path) is { } free && unwritten + settings.SpaceToSpare - free is > 0 and long lacking
            ? new SpeechModelFetched(SpeechModelFailure.NoSpace, "the disk has too little room", Short: lacking)
            : null;
    }

    private async Task<SpeechModelFetched> FetchAsync(SpeechModelDownload download, CancellationToken cancellationToken)
    {
        if (download.IsCalledOff)
        {
            return SpeechModelFetched.Whole;
        }

        logger.LogInformation("The speech model {Model} is being downloaded.", download.Model.Id.Value);
        board.Receive(download, BytesOf(download.Model));

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<SpeechModelFetched> fetching = FetchFilesAsync(download, stop.Token);
        Task looking = LookMeanwhileAsync(stop.Token);

        await Task.WhenAny(fetching, download.CalledOff);
        await stop.CancelAsync();
        await Task.WhenAll(fetching, looking).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        cancellationToken.ThrowIfCancellationRequested();

        return download.IsCalledOff ? SpeechModelFetched.Whole : await fetching;
    }

    private async Task LookMeanwhileAsync(CancellationToken stop)
    {
        while (await WaitAsync(settings.BetweenLooks, stop))
        {
            await rounds.RunAsync(() => TakeStockAsync(stop), stop);
        }
    }

    private async Task<SpeechModelFetched> FetchFilesAsync(SpeechModelDownload download, CancellationToken cancellationToken)
    {
        foreach (SpeechModelFile file in download.Model.Files.Where(file => folder.StandingOf(file) is not SpeechModelFiles.Checked))
        {
            SpeechModelFetched fetched = await FetchAsync(download, file, cancellationToken);

            if (fetched.Failure is not null)
            {
                return fetched;
            }
        }

        return SpeechModelFetched.Whole;
    }

    private async Task<SpeechModelFetched> FetchAsync(SpeechModelDownload download, SpeechModelFile file, CancellationToken cancellationToken)
    {
        long before = BytesOf(download.Model);
        long received = before;

        try
        {
            SpeechModelFetched fetched = await fetcher.FetchAsync(
                file,
                folder.PartOf(file),
                came =>
                {
                    received = before + came;
                    board.Receive(download, received);
                },
                cancellationToken);

            if (fetched.Failure is null)
            {
                fetched = board.PutInPlace(download, file) ?? fetched;
            }

            return fetched with { Short = LackingWhen(fetched, download.Model.Bytes - received) };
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
        Task toldToLook = told.WaitAsync(either.Token);

        await Task.WhenAny(elapsed, toldToLook);
        await either.CancelAsync();
        await Task.WhenAll(elapsed, toldToLook).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        return !stoppingToken.IsCancellationRequested;
    }
}
