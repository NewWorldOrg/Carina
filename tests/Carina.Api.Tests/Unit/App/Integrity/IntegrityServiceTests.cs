using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Base;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Integrity;
using Carina.Infrastructure.Recordings;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Api.Tests.Unit.App.Integrity;

[Trait("Category", "Unit")]
public sealed class IntegrityServiceTests
{
    private static readonly OutputRoot Root = new("primary");

    private static readonly DateTime LastWrittenAt = new(2026, 9, 10, 2, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime NoticedAt = new(2026, 9, 10, 3, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime ThrownAt = new(2026, 9, 10, 4, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task AClientThatCancelsRightAfterTheEraseCompletesStillGetsTheFindingThrownAway()
    {
        IntegrityCheckId checkId = IntegrityCheckId.New();
        IntegrityCheck check = IntegrityCheck.Rehydrate(checkId, NoticedAt, NoticedAt, 0, 0, 0, 0, 0, 0, 0);
        IntegrityFinding finding = IntegrityFinding.NoLedgerRow(
            checkId,
            Root,
            "stray.m2ts",
            100,
            NoticedAt,
            LastWrittenAt);

        using var callerGaveUp = new CancellationTokenSource();
        var checks = new ThrowsWhenTheCallerHasGivenUp(check, finding);
        using IntegrityCheckJob sweeps = Sweeps();

        var service = new IntegrityService(
            sweeps,
            checks,
            new IntegrityClaimDomainService(new NoLedgerRows(), new NoDeclaredFiles(), new NoWrittenPlaces(), new HeldOutputRootMounts(), new HeldRecordingMoves()),
            new EraserThatCancelsTheCaller(callerGaveUp),
            new FindingDisposals(),
            new IntegritySettings(),
            new FixedTimeProvider(ThrownAt),
            NullLogger<IntegrityService>.Instance);

        ServiceResult<FindingThrownAway, FindingDisposalFailure> result =
            await service.ThrowAwayAsync(finding.Id, callerGaveUp.Token);

        Assert.True(result.IsSuccess);
        Assert.NotNull(finding.ThrownAwayAt);
        Assert.Equal(ThrownAt, finding.ThrownAwayAt);
    }

    [Fact]
    public async Task AFileTheDriverCouldNotBeReachedForIsAWarningThatCarriesWhatWasThrown()
    {
        IntegrityCheckId checkId = IntegrityCheckId.New();
        IntegrityCheck check = IntegrityCheck.Rehydrate(checkId, NoticedAt, NoticedAt, 0, 0, 0, 0, 0, 0, 0);
        IntegrityFinding finding = IntegrityFinding.NoLedgerRow(
            checkId,
            Root,
            "stray.m2ts",
            100,
            NoticedAt,
            LastWrittenAt);
        IOException thrown = new("the socket was not there");
        RecordedStartup heard = new();
        using IntegrityCheckJob sweeps = Sweeps();

        IntegrityService service = new(
            sweeps,
            new ThrowsWhenTheCallerHasGivenUp(check, finding),
            new IntegrityClaimDomainService(new NoLedgerRows(), new NoDeclaredFiles(), new NoWrittenPlaces(), new HeldOutputRootMounts(), new HeldRecordingMoves()),
            new EraserThatCouldNotReachTheDriver(thrown),
            new FindingDisposals(),
            new IntegritySettings(),
            new FixedTimeProvider(ThrownAt),
            heard.For<IntegrityService>());

        ServiceResult<FindingThrownAway, FindingDisposalFailure> result =
            await service.ThrowAwayAsync(finding.Id, CancellationToken.None);

        SaidLine line = Assert.Single(heard.By<IntegrityService>(LogLevel.Warning));

        Assert.False(result.IsSuccess);
        Assert.Contains(thrown.Message, line.Thrown, StringComparison.Ordinal);
        Assert.Contains(nameof(IOException), line.Thrown, StringComparison.Ordinal);
        Assert.Equal(nameof(StrayErasureFault.DriverUnreachable), line.Only("Fault"));
        Assert.Equal("the driver did not answer", line.Only("Note"));
    }

    private static IntegrityCheckJob Sweeps()
    {
        IServiceScopeFactory scopes = new ServiceCollection().BuildServiceProvider()
            .GetRequiredService<IServiceScopeFactory>();

        return new IntegrityCheckJob(
            scopes,
            new SurveyNeverAskedInTheseTests(),
            new NoWrittenPlaces(),
            new OutputRootMounts(new IntegritySettings()),
            new IntegritySettings(),
            new FixedTimeProvider(ThrownAt),
            NullLogger<IntegrityCheckJob>.Instance);
    }

    private sealed class SurveyNeverAskedInTheseTests : IRecordingFileSurvey
    {
        public Task<IReadOnlyList<OutputRoot>> RootsAsync(CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<RootListing> ListAsync(OutputRoot root, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class NoLedgerRows : IRecordingLedger
    {
        public Task<IReadOnlyList<LedgerFile>> ListAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<LedgerFile>>([]);
    }

    private sealed class NoWrittenPlaces : IWrittenFileSurvey
    {
        public IReadOnlyList<OutputRoot> Places => [];

        public Task<RootListing> ListAsync(OutputRoot place, CancellationToken cancellationToken)
            => throw new InvalidOperationException("These tests walk no place.");

        public IReadOnlyList<DeclaredFile> Claimed(
            IReadOnlyList<LedgerFile> ledger,
            IReadOnlyList<DeclaredFile> declared)
            => declared;

        public IReadOnlyList<DrawnPicture> Drawn(IReadOnlyList<LedgerFile> ledger) => [];
    }

    private sealed class NoDeclaredFiles : IEncodeWorkLedger
    {
        public Task<IReadOnlyList<DeclaredFile>> ListAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<DeclaredFile>>([]);
    }

    private sealed class EraserThatCouldNotReachTheDriver(Exception thrown) : IStrayFileEraser
    {
        public Task<StrayFileErasure> EraseAsync(IntegrityFinding finding, CancellationToken cancellationToken)
            => Task.FromResult(StrayFileErasure.Refused(
                StrayErasureFault.DriverUnreachable,
                "the driver did not answer",
                cause: thrown));
    }

    private sealed class EraserThatCancelsTheCaller(CancellationTokenSource caller) : IStrayFileEraser
    {
        public Task<StrayFileErasure> EraseAsync(IntegrityFinding finding, CancellationToken cancellationToken)
        {
            caller.Cancel();

            return Task.FromResult(StrayFileErasure.Erased(fileRemoved: true));
        }
    }

    private sealed class ThrowsWhenTheCallerHasGivenUp(IntegrityCheck check, IntegrityFinding finding)
        : IIntegrityCheckRepository
    {
        public Task SaveAsync(IntegrityReport report, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IntegrityCheck?> LatestAsync(CancellationToken cancellationToken)
            => Task.FromResult<IntegrityCheck?>(check);

        public Task<PaginatedList<IntegrityFinding>> ListFindingsAsync(
            IntegrityCheckId checkId,
            IntegrityFindingQuery query,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IntegrityFinding?> FindFindingAsync(
            IntegrityCheckId checkId,
            IntegrityFindingId findingId,
            CancellationToken cancellationToken)
            => Task.FromResult(checkId.Equals(check.Id) && findingId.Equals(finding.Id) ? finding : null);

        public Task<bool> ThrowAwayFindingAsync(
            IntegrityCheckId checkId,
            IntegrityFindingId findingId,
            DateTime at,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            finding.ThrowAway(at);

            return Task.FromResult(true);
        }
    }
}
