using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

internal sealed class HeldTrainer : ISegmentTrainer
{
    public IReadOnlyList<ThemeQuestion> Questions { get; set; } = [];

    public Exception? Failure { get; set; }

    public Func<Task>? WhileLearning { get; set; }

    public List<AdoptedModel?> Asked { get; } = [];

    public async Task<LearningResult> TrainAsync(AdoptedModel? inUse, Func<CancellationToken, Task<bool>> mayGoOn, CancellationToken cancellationToken)
    {
        Asked.Add(inUse);

        if (WhileLearning is { } meanwhile)
        {
            await meanwhile();
        }

        if (Failure is { } failure)
        {
            throw failure;
        }

        return await mayGoOn(cancellationToken) ? LearningResult.Of(Questions, SeriesLinks.None, inUse) : LearningResult.Stopped;
    }
}

internal sealed class RefusingRounds(HeldSegmentLearningRounds held) : ISegmentLearningRoundRepository
{
    public Exception? Refusal { get; set; }

    public Exception? Unreadable { get; set; }

    public Func<Task>? BeforeTheTurn { get; set; }

    public Task<bool> TakenAsync(DateOnly day, CancellationToken cancellationToken) => held.TakenAsync(day, cancellationToken);

    public Task<bool> TakeAsync(SegmentLearningRound round, CancellationToken cancellationToken)
        => Refusal is { } refusal ? throw refusal : held.TakeAsync(round, cancellationToken);

    public Task<DateTime?> LastReadAsync(CancellationToken cancellationToken)
        => Unreadable is { } failure ? throw failure : held.LastReadAsync(cancellationToken);

    public Task<LearningFigures?> LatestFiguresAsync(CancellationToken cancellationToken) => held.LatestFiguresAsync(cancellationToken);

    public async Task<IAsyncDisposable?> HoldAsync(CancellationToken cancellationToken)
    {
        if (BeforeTheTurn is { } meanwhile)
        {
            await meanwhile();
        }

        return await held.HoldAsync(cancellationToken);
    }
}

internal sealed class KeptLines<T> : ILogger<T>
{
    private readonly Lock gate = new();

    private readonly List<(LogLevel Level, string Line, Exception? Failure)> lines = [];

    public IReadOnlyList<(LogLevel Level, string Line, Exception? Failure)> Lines
    {
        get
        {
            lock (gate)
            {
                return [.. lines];
            }
        }
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
        => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);

        lock (gate)
        {
            lines.Add((logLevel, formatter(state, exception), exception));
        }
    }
}

internal sealed class SegmentTrainingHarness : IDisposable
{
    public static readonly DateTime Start = new(2026, 11, 1, 18, 30, 0, DateTimeKind.Utc);

    private const int Weeks = 4;

    private static readonly string[] Series = ["架空の物語", "べつの航海", "さらに別の庭"];

    private readonly ServiceProvider provider;

    public SegmentTrainingHarness()
    {
        Busyness = new HeldBusyness(() => new Busyness(Recording, false, null));
        Store = new RefusingRounds(Rounds);
        provider = new ServiceCollection()
            .AddSingleton<IBusynessReader>(Busyness)
            .AddScoped<IOccupancyReader, OccupancyReader>()
            .AddSingleton<ISegmentModelVersionRepository>(Versions)
            .AddSingleton<ISegmentLearningRoundRepository>(Store)
            .AddSingleton<ILearningMaterialChanges>(Changes)
            .AddSingleton<ISegmentTrainer>(Trainer)
            .AddSingleton<TimeProvider>(Clock)
            .AddScoped<IAtomicWrite, UnguardedWrites>()
            .AddScoped<SegmentLearningRoundDomainService>()
            .BuildServiceProvider();
    }

    public static IReadOnlyList<ThemeQuestion> TeachingEnough { get; } = [.. Taught(openings: 3, endings: 2), Taught(openings: 1, endings: 0)[0] with { Decided = null, IsDecidedByOtherEpisodes = false }];

    public static IReadOnlyList<ThemeQuestion> TeachingTooLittle { get; } = Taught(openings: 2, endings: 1);

    public static AdoptedModel Learned { get; } = LearningResult.Of(TeachingEnough, SeriesLinks.None, null).Model!;

    public HandTurnedClock Clock { get; } = new(new DateTimeOffset(Start));

    public HeldBusyness Busyness { get; }

    public HeldSegmentModelVersions Versions { get; } = new();

    public HeldSegmentLearningRounds Rounds { get; } = new();

    public RefusingRounds Store { get; }

    public HeldTrainer Trainer { get; } = new();

    public HeldLearningMaterialChanges Changes { get; } = new();

    public KeptLines<SegmentTrainingJob> Log { get; } = new();

    public bool Recording { get; set; }

    public DateTime Now => Clock.GetUtcNow().UtcDateTime;

    public SegmentTrainingJob Job(SegmentTrainingSettings? settings = null)
        => new(provider.GetRequiredService<IServiceScopeFactory>(), settings ?? SegmentTrainingSettings.Default, Clock, Log);

    public void Dispose() => provider.Dispose();

    private static ThemeQuestion[] Taught(int openings, int endings)
        =>
        [
            .. Series.Take(openings).SelectMany(series => Enumerable.Range(0, Weeks).Select(week => Decided(series, week, SegmentKind.Opening, 60))),
            .. Series.Take(endings).SelectMany(series => Enumerable.Range(0, Weeks).Select(week => Decided(series, week, SegmentKind.Ending, week is 0 ? 75 : 60))),
        ];

    private static ThemeQuestion Decided(string series, int week, SegmentKind kind, double starts)
        => new(
            new SeriesMember(RecordingId.New(), new NetworkId(1), new ServiceId(1), series, Start.AddDays(-7 * (week + 1))),
            kind,
            [At(kind, 60, level: 1), At(kind, 200, level: -1)])
        {
            Decided = Place(kind, starts),
            IsDecidedByOtherEpisodes = true,
        };

    private static ThemeCandidate At(SegmentKind kind, double starts, double level)
    {
        double[] clues = new double[ThemeModel.Clues];

        clues[(int)ThemeClue.Level] = level;

        return new ThemeCandidate(Place(kind, starts), clues);
    }

    private static ThemePlace Place(SegmentKind kind, double starts) => new(kind, TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(starts + 80));
}
