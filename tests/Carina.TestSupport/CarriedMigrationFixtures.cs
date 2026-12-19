using Carina.Domain.Encodings;
using Carina.Domain.Migration;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Rules;

namespace Carina.TestSupport;

public static class CarriedMigrationFixtures
{
    public static readonly DateTime Began = new(2026, 9, 8, 3, 0, 0, DateTimeKind.Utc);

    public static readonly DateTime Ended = new(2026, 9, 8, 4, 0, 0, DateTimeKind.Utc);

    public static readonly MigrationSourceName Source = new("the recording system being replaced");

    public static readonly ServiceKey InReach = ServiceKey.Of(32736, 1024);

    public static readonly ServiceKey Elsewhere = ServiceKey.Of(32737, 2048);

    public static readonly OutputRoot Root = new("carried");

    public static IReadOnlyList<RescannedService> Rescanned() => [new RescannedService(InReach, "a station")];

    public static SourceRecording Recording(long id)
        => new(id, "a programme", Began, Ended, InReach, new EventId(4321));

    public static SourceRecording RecordingOfNoProgramme(long id)
        => new(id, "a programme", Began, Ended, InReach, null);

    public static SourceRecordingFile AsBroadcast(long recordingId, string path, long size)
        => new(recordingId, path, SourceFileKind.AsBroadcast, size);

    public static SourceFile OnDisk(string path, long size) => new(path, size);

    public static SourceLedger Ledger(
        IReadOnlyList<SourceRecording>? recordings = null,
        IReadOnlyList<SourceRecordingFile>? files = null,
        IReadOnlyList<SourceRule>? rules = null,
        IReadOnlyList<SourceChannelDefinition>? channels = null)
        => new(Source, recordings ?? [], files ?? [], rules ?? [], [], channels ?? []);

    public static SourceRule Rule(
        long id,
        string keyword = "hill",
        bool enabled = true,
        int days = SourceWeek.EveryDay)
        => new(
            id,
            keyword,
            enabled,
            new SourceRuleTerms(
                keyword,
                string.Empty,
                SourceRuleFields.Title | SourceRuleFields.Summary,
                SourceRuleFields.Title | SourceRuleFields.Summary,
                [],
                [],
                [],
                days),
            SourceRuleReach.Plain);

    public static SourceChannelDefinition Channel(long id, ServiceKey service, string physicalChannel = "21")
        => new(id, "an old name", SourceBroadcastKind.Terrestrial, service, physicalChannel);

    public static MigrationRoll Rolled(SourceLedger ledger, IReadOnlyList<SourceFile> onDisk)
        => MigrationClassifier.Over(ledger, onDisk, RescannedService.InReach(Rescanned()));
}

public sealed class MigrationBench
{
    public MigrationBench(TimeProvider clock)
    {
        Clock = clock;
        Profile = EncodeProfile.Define(
            EncodeProfileId.New(),
            new EncodeLabel("Viewing"),
            EncodeCodec.H264,
            EncodeResolution.AsSource,
            Deinterlace.EveryFrame,
            new ConstantRateFactor(22),
            new ConstantQuantiser(24),
            CarriedMigrationFixtures.Began);
        Destination = EncodeDestination.Define(
            EncodeDestinationId.New(),
            new EncodeLabel("Encodes"),
            new OutputRoot("encodes"),
            Profile.Id,
            CarriedMigrationFixtures.Began);
        Profiles.Profiles.Add(Profile);
        Destinations.Destinations.Add(Destination);
        Encodes = new HeldMigrationEncodeSet(new EncodeSetDomainService(AutoRun, Profiles, Destinations, new HeldEncodeQualityMeasurements(), new UnguardedWrites()));
    }

    public MigrationJournal Journal { get; } = new();

    public TimeProvider Clock { get; }

    public EncodeProfile Profile { get; }

    public EncodeDestination Destination { get; }

    public HeldAddedRules Rules { get; } = new();

    public HeldEncodeJobs Jobs { get; } = new();

    public HeldEncodeProfiles Profiles { get; } = new();

    public HeldEncodeDestinations Destinations { get; } = new();

    public HeldEncodeAutoRun AutoRun { get; } = new();

    public HeldMigrationEncodeSet Encodes { get; }

    public MigrationCarriageDomainService Carriage(IMigrationCarrier carrier, IRecordingRepository recordings)
        => new(carrier, recordings, Rules, Jobs, Encodes, Clock);
}

public sealed class MigrationJournal
{
    public List<string> Steps { get; } = [];
}

public sealed class HeldMigratedRecordings(MigrationJournal journal) : IRecordingRepository
{
    public List<Recording> Written { get; } = [];

    public Exception? WhenAdding { get; set; }

    public int WrittenBeforeItRefuses { get; set; }

    public Task AddAsync(Recording recording, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);

        journal.Steps.Add($"row {recording.FileName.Value}");

        if (WhenAdding is { } refused && Written.Count >= WrittenBeforeItRefuses)
        {
            throw refused;
        }

        Written.Add(recording);

        return Task.CompletedTask;
    }

    public Task<Recording?> FindAsync(RecordingId id, CancellationToken cancellationToken)
        => Task.FromResult(Written.FirstOrDefault(recording => recording.Id.Equals(id)));

    public Task<IReadOnlyList<Recording>> ListInFlightAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Recording>>([]);

    public Task<IReadOnlyList<Recording>> ListForReservationAsync(
        ReservationId reservationId,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Recording>>([]);

    public Task SaveAsync(Recording recording, CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class ScriptedCarrier(MigrationJournal journal) : IMigrationCarrier
{
    private readonly Dictionary<string, MigrationCarry> answers = new(StringComparer.Ordinal);

    public OutputRoot Into { get; } = CarriedMigrationFixtures.Root;

    public List<string> Named { get; } = [];

    public MigrationCarry Otherwise { get; set; } = MigrationCarry.Linked();

    public MigrationRootStanding Standing { get; set; } = MigrationRootStanding.Empty;

    public MigrationCarryStanding WouldCarry { get; set; } = MigrationCarryStanding.WouldBeAHardLink;

    public Task<MigrationRootStanding> StandingAsync(CancellationToken cancellationToken)
        => Task.FromResult(Standing);

    public Task<MigrationCarryStanding> WouldCarryAsync(CancellationToken cancellationToken)
        => Task.FromResult(WouldCarry);

    public void Answers(string sourcePath, MigrationCarry carry) => answers[sourcePath] = carry;

    public Task<MigrationCarry> CarryAsync(
        string sourcePath,
        RecordingFileName name,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);

        journal.Steps.Add($"link {sourcePath}");
        Named.Add(name.Value);

        return Task.FromResult(answers.GetValueOrDefault(sourcePath, Otherwise));
    }
}

public sealed class HeldAddedRules : IRuleRepository
{
    public List<Rule> Rules { get; } = [];

    public Task<Rule?> FindAsync(RuleId id, CancellationToken cancellationToken)
        => Task.FromResult(Rules.FirstOrDefault(rule => rule.Id.Equals(id)));

    public Task<IReadOnlyList<Rule>> ListAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Rule>>([.. Rules]);

    public Task<IReadOnlyList<Rule>> ListEnabledByPrecedenceAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Rule>>([.. Rules.Where(rule => rule.Enabled)]);

    public Task AddAsync(Rule rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);

        Rules.Add(rule);

        return Task.CompletedTask;
    }

    public Task SaveAsync(Rule rule, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task RemoveAsync(Rule rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);

        Rules.RemoveAll(held => held.Id.Equals(rule.Id));

        return Task.CompletedTask;
    }
}
