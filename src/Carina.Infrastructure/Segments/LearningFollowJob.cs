using Carina.Domain.Driver;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Driver;
using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Segments;

public sealed record LearningLook(int Recovered, int Began, int Following)
{
    public bool SaysAnything => Recovered > 0 || Began > 0;
}

public sealed class LearningFollowJob(
    IServiceScopeFactory scopes,
    ILearningFollower follower,
    FollowedToTheEnd finished,
    LearningRecords records,
    IOutputRootMounts mounts,
    BoundedDiskReads reads,
    LearningFollowSettings settings,
    IDriverSignals signals,
    TimeProvider clock,
    ILogger<LearningFollowJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A look for recordings to follow for their learning data");

    public const int MostRecoveredAtOnce = 1000;

    private readonly Dictionary<RecordingId, Follow> follows = [];

    private readonly SignalledWait wait = new(clock);

    private bool recovered;

    public IReadOnlyCollection<RecordingId> Following => [.. follows.Keys];

    public static bool WakesOn(string name) => string.Equals(name, DriverEvents.RecordingProgress, StringComparison.Ordinal);

    public async Task<LearningLook> LookAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        ILearningWorklist worklist = scope.ServiceProvider.GetRequiredService<ILearningWorklist>();
        int putBack = recovered
            ? 0
            : await RecoverAsync(scope.ServiceProvider.GetRequiredService<LearningExtractionRecoveryDomainService>(), cancellationToken);

        recovered = true;

        IReadOnlyList<Recording> recording = await worklist.BeingRecordedAsync(
            [.. mounts.All().Select(mounted => mounted.Root)],
            cancellationToken);

        Reap();
        await TellAsync(worklist, recording, cancellationToken);

        int began = await FollowEachAsync(scope.ServiceProvider.GetRequiredService<ProgrammeEndDomainService>(), recording, cancellationToken);

        return new LearningLook(putBack, began, follows.Count);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using IDisposable subscription = signals.Subscribe(Woken);
        TimeSpan waiting = settings.BeforeFirstLook;

        try
        {
            while (await WaitAsync(waiting, stoppingToken))
            {
                waiting = settings.BetweenLooks;
                await LookOnceAsync(stoppingToken);
            }
        }
        finally
        {
            await LetGoAsync();
        }
    }

    private async Task LookOnceAsync(CancellationToken stoppingToken)
    {
        await rounds.RunAsync(async () => Told(await LookAsync(stoppingToken)), stoppingToken);
    }

    private async Task<int> RecoverAsync(LearningExtractionRecoveryDomainService recovery, CancellationToken cancellationToken)
    {
        int putBack = 0;

        foreach (LearningExtraction left in await records.ListAsync(LearningExtractionState.Following, MostRecoveredAtOnce, cancellationToken))
        {
            if (!await recovery.PutsBackAsync(left, cancellationToken))
            {
                continue;
            }

            bool putBackHere = await ChangedAsync(
                left.RecordingId,
                record => record.PutBack(LearningExtractionState.Following, ExtractionVersion.Current, Now()),
                cancellationToken);

            putBack += putBackHere ? 1 : 0;
        }

        return putBack;
    }

    private async Task<int> FollowEachAsync(
        ProgrammeEndDomainService programmeEnds,
        IReadOnlyList<Recording> recording,
        CancellationToken cancellationToken)
    {
        int began = 0;

        foreach (Recording being in recording)
        {
            if (follows.ContainsKey(being.Id)
                || await HeldSource.OfAsync(mounts, reads, being, cancellationToken) is not { } held)
            {
                continue;
            }

            began += await BeganAsync(programmeEnds, being, held, cancellationToken) ? 1 : 0;
        }

        return began;
    }

    private async Task<bool> BeganAsync(
        ProgrammeEndDomainService programmeEnds,
        Recording being,
        HeldSource held,
        CancellationToken cancellationToken)
    {
        bool followed = false;

        try
        {
            followed = await FollowedFromTheHeadAsync(programmeEnds, being, cancellationToken);

            if (followed)
            {
                Begin(being, held);
            }

            return followed;
        }
        finally
        {
            if (!followed)
            {
                held.Dispose();
            }
        }
    }

    private async Task<bool> FollowedFromTheHeadAsync(
        ProgrammeEndDomainService programmeEnds,
        Recording recording,
        CancellationToken cancellationToken)
    {
        DateTime now = Now();

        if (await records.FindAsync(recording.Id, cancellationToken) is not null)
        {
            return await ChangedAsync(recording.Id, found => found.FollowFromTheHead(ExtractionVersion.Current, now), cancellationToken);
        }

        await records.AddAsync(
            LearningExtraction.Following(recording.Id, await CopyAsync(programmeEnds, recording, cancellationToken), ExtractionVersion.Current, now),
            cancellationToken);

        return true;
    }

    private async Task<bool> ChangedAsync(RecordingId id, Func<LearningExtraction, bool> change, CancellationToken cancellationToken)
        => await records.ChangeAsync(id, change, cancellationToken) is ExtractionChange.Written;

    private async Task TellAsync(ILearningWorklist worklist, IReadOnlyList<Recording> recording, CancellationToken cancellationToken)
    {
        HashSet<RecordingId> stillRecording = [.. recording.Select(being => being.Id)];

        foreach (Follow follow in follows.Values.Where(follow => !stillRecording.Contains(follow.Recording.Id) && !follow.Recording.HasGone))
        {
            RecordingStanding? standing = await worklist.StandingAsync(follow.Recording.Id, cancellationToken);

            if (standing is null)
            {
                follow.Recording.Went();
            }
            else
            {
                follow.Recording.Ended();
            }
        }
    }

    private void Begin(Recording recording, HeldSource held)
    {
        FollowedRecording followed = new(recording.Id, held.Path, recording.ServiceId, ExtractionVersion.Current);
        CancellationTokenSource stopping = new();
        Task running = Task.Run(() => FollowToTheEndAsync(followed, held, stopping.Token), CancellationToken.None);

        follows[recording.Id] = new Follow(followed, stopping, running);
    }

    private async Task FollowToTheEndAsync(FollowedRecording followed, HeldSource held, CancellationToken cancellationToken)
    {
        using HeldSource reading = held;

        await follower.FollowAsync(followed, cancellationToken);

        if (!cancellationToken.IsCancellationRequested)
        {
            finished.Tell(followed.Id);
        }
    }

    private void Reap()
    {
        foreach (Follow follow in follows.Values.Where(follow => follow.Running.IsCompleted).ToArray())
        {
            follows.Remove(follow.Recording.Id);
            follow.Stopping.Dispose();

            if (follow.Running.Exception is { } failure)
            {
                logger.LogError(failure, "Following recording {Recording} for its learning data failed.", follow.Recording.Id.Wire);
            }
        }
    }

    private async Task LetGoAsync()
    {
        Follow[] stopping = [.. follows.Values];

        follows.Clear();

        foreach (Follow follow in stopping)
        {
            await follow.Stopping.CancelAsync();
        }

        foreach (Follow follow in stopping)
        {
            await EndedAsync(follow);
            follow.Stopping.Dispose();
        }
    }

    private static async Task EndedAsync(Follow follow)
        => await follow.Running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    private static async Task<ProgrammeCopy> CopyAsync(
        ProgrammeEndDomainService programmeEnds,
        Recording recording,
        CancellationToken cancellationToken)
        => ProgrammeCopy.Of(recording, await programmeEnds.EndsAtAsync(recording, cancellationToken));

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private void Woken(string name)
    {
        if (WakesOn(name))
        {
            wait.Signal();
        }
    }

    private Task<bool> WaitAsync(TimeSpan waiting, CancellationToken stoppingToken) => wait.WaitAsync(waiting, stoppingToken);

    private void Told(LearningLook look)
    {
        if (!look.SaysAnything)
        {
            return;
        }

        logger.LogInformation(
            "A look for recordings to follow for their learning data put back {Recovered} record(s) left running, began "
            + "{Began} follow(s), and leaves {Following} follow(s) running.",
            look.Recovered,
            look.Began,
            look.Following);
    }

    private sealed record Follow(FollowedRecording Recording, CancellationTokenSource Stopping, Task Running);
}
