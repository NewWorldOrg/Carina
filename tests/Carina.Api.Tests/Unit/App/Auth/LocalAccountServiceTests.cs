using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.BroadcastTestSupport;
using Carina.Domain.Auth;
using Carina.Domain.Channels;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Auth;
using Carina.Infrastructure.Streaming;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Api.Tests.Unit.App.Auth;

[Trait("Category", "Unit")]
public sealed class LocalAccountServiceTests
{
    private const string Password = "a password long enough";

    private const string Caller = "10.0.0.9";

    private const string Carrier = "0123456789abcdefghijklmnopqrstuvwxyz-_ABCDE";

    private static readonly PasswordHashPolicy WeakerThanTheCurrentPolicy = new(12288, 3, 1, 16, 32);

    private static readonly TimeSpan LongBeforeThisSignIn = TimeSpan.FromDays(30);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HeldClock clock = new(new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero));

    private readonly HeldLocalAccount accounts = new();

    private readonly HeldAuthSessions sessions = new();

    private readonly PlaybackGrantStore grants = new(
        new HeldClock(new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero)),
        PlaybackGrantPolicy.Default);

    private static readonly LiveSessionKey Watched = new(new NetworkId(32736), new ServiceId(1024), LiveProfile.Hd30);

    private readonly CountingPasswordHasher hasher = new(new QuickPasswordHasher());

    private readonly HlsKeys playlists = new(new HlsSettings(), TimeProvider.System, NullLogger<HlsKeys>.Instance);

    private readonly RecordedStartup log = new();

    private LocalAccountService? held;

    [Fact]
    public async Task TheRightUsernameAndPasswordStartASessionForThatAccount()
    {
        Seed();

        LoginOutcome outcome = await LogInAsync(FirstCredentials.Username, Password);

        Assert.NotNull(outcome.Session);
        Assert.Equal(FirstCredentials.Username, outcome.Session.Subject.Value);
        Assert.Equal(FirstCredentials.Username, outcome.Session.DisplayName);
        Assert.Equal(AuthMethod.Local, outcome.Session.Method);
        Assert.Single(sessions.Sessions);
    }

    [Fact]
    public async Task AWrongPasswordStartsNothing()
    {
        Seed();

        LoginOutcome outcome = await LogInAsync(FirstCredentials.Username, "the wrong password");

        Assert.Null(outcome.Session);
        Assert.Empty(sessions.Sessions);
    }

    [Fact]
    public async Task AUsernameThatIsNotTheAccountsIsRefusedEvenWithTheRightPassword()
    {
        Seed();

        LoginOutcome outcome = await LogInAsync("someone-else", Password);

        Assert.Null(outcome.Session);
    }

    [Fact]
    public async Task AnUnknownUsernameCostsTheSameKeyDerivationAsAKnownOneSoTheTimingTellsNothing()
    {
        Seed();
        hasher.Reset();

        await LogInAsync(FirstCredentials.Username, "the wrong password");
        int forAKnownName = hasher.Derivations;

        hasher.Reset();
        accounts.Account = null;

        await LogInAsync("nobody-by-that-name", "the wrong password");

        Assert.Equal(forAKnownName, hasher.Derivations);
        Assert.NotEqual(0, hasher.Derivations);
    }

    [Fact]
    public async Task AnEmptyPasswordIsRefusedRatherThanHandedToTheHasher()
    {
        Seed();
        hasher.Reset();

        LoginOutcome outcome = await LogInAsync(FirstCredentials.Username, string.Empty);

        Assert.Null(outcome.Session);
        Assert.Equal(0, hasher.Derivations);
    }

    [Fact]
    public async Task TheCallerIsHeldOffOnceItHasSpentThePolicysWrongTries()
    {
        Seed();

        for (int attempt = 0; attempt < LoginRatePolicy.Default.FailuresBeforeRefusing; attempt++)
        {
            Assert.Null((await LogInAsync(FirstCredentials.Username, "the wrong password")).RetryAt);
        }

        LoginOutcome outcome = await LogInAsync(FirstCredentials.Username, Password);

        Assert.Null(outcome.Session);
        Assert.Equal(clock.GetUtcNow().UtcDateTime + LoginRatePolicy.Default.Window, outcome.RetryAt);
    }

    [Fact]
    public async Task ARightPasswordBeforeTheLimitClearsWhatTheWrongOnesBuiltUp()
    {
        Seed();

        for (int attempt = 0; attempt < LoginRatePolicy.Default.FailuresBeforeRefusing - 1; attempt++)
        {
            await LogInAsync(FirstCredentials.Username, "the wrong password");
        }

        await LogInAsync(FirstCredentials.Username, Password);

        for (int attempt = 0; attempt < LoginRatePolicy.Default.FailuresBeforeRefusing - 1; attempt++)
        {
            Assert.Null((await LogInAsync(FirstCredentials.Username, "the wrong password")).RetryAt);
        }
    }

    [Fact]
    public async Task TriesSentTogetherCannotOutnumberThePolicyWhileTheirPasswordsAreStillBeingChecked()
    {
        Seed();
        using var checking = new HeldUpPasswordHasher(new QuickPasswordHasher());
        LocalAccountService service = Service(accounts, checking);
        int allowed = LoginRatePolicy.Default.FailuresBeforeRefusing;
        int sent = allowed + 3;

        Task<ServiceResult<LoginOutcome>>[] tries =
        [
            .. Enumerable.Range(0, sent).Select(_ => Task.Run(() => service.LogInAsync(
                new LoginAttempt(FirstCredentials.Username, "the wrong password", "a device", Caller),
                Cancel))),
        ];

        await checking.UntilAsync(() => checking.Entered + tries.Count(attempt => attempt.IsCompleted) == sent);
        checking.Release();

        LoginOutcome[] answered = [.. (await Task.WhenAll(tries)).Select(result => result.Data!)];

        Assert.Equal(allowed, checking.Entered);
        Assert.Equal(sent - allowed, answered.Count(outcome => outcome.RetryAt is not null));
    }

    [Fact]
    public async Task AGoodSignInUnderAHashWeakerThanThePolicyLeavesTheStoredHashMeetingIt()
    {
        SeedUnder(WeakerThanTheCurrentPolicy);

        Assert.NotNull((await LogInAsync(FirstCredentials.Username, Password)).Session);

        Assert.False(PasswordHashPolicy.Default.NeedsRehash(accounts.Account!.PasswordHash));
        Assert.Equal(1, accounts.Saves);
    }

    [Fact]
    public async Task TheRemadeHashIsStillOpenedByTheSamePassword()
    {
        SeedUnder(WeakerThanTheCurrentPolicy);

        await LogInAsync(FirstCredentials.Username, Password);

        Assert.NotNull((await LogInAsync(FirstCredentials.Username, Password)).Session);
        Assert.Null((await LogInAsync(FirstCredentials.Username, "the wrong password")).Session);
    }

    [Fact]
    public async Task AHashThatAlreadyMeetsThePolicyIsNotWrittenBackOnEverySignIn()
    {
        Seed();

        Assert.NotNull((await LogInAsync(FirstCredentials.Username, Password)).Session);

        Assert.Equal(0, accounts.Saves);
    }

    [Fact]
    public async Task AWrongPasswordRemakesNothingHoweverWeakTheStoredHashIs()
    {
        SeedUnder(WeakerThanTheCurrentPolicy);
        string held = accounts.Account!.PasswordHash.Value;

        Assert.Null((await LogInAsync(FirstCredentials.Username, "the wrong password")).Session);

        Assert.Equal(held, accounts.Account.PasswordHash.Value);
        Assert.Equal(0, accounts.Saves);
    }

    [Fact]
    public async Task ARemadeHashIsNotThePasswordHavingBeenChanged()
    {
        SeedUnder(WeakerThanTheCurrentPolicy);

        await LogInAsync(FirstCredentials.Username, Password);

        Assert.Equal(Now() - LongBeforeThisSignIn, accounts.Account!.PasswordChangedAt);
        Assert.NotEqual(Now(), accounts.Account.PasswordChangedAt);
    }

    [Fact]
    public async Task ASignInSucceedsEvenWhenTheRemadeHashCannotBeWrittenBackAndTheFailureIsSaidOnce()
    {
        DbUpdateException refusal = new("the account row cannot be written just now");
        var refusing = new RefusingLocalAccount(AccountUnderAWeakerHash(), refusal);

        ServiceResult<LoginOutcome> asked = await Service(refusing).LogInAsync(
            new LoginAttempt(FirstCredentials.Username, Password, "a device", Caller),
            Cancel);

        Assert.NotNull(asked.Data!.Session);
        Assert.Single(sessions.Sessions);
        Assert.Equal(1, refusing.Saves);

        SaidLine said = Assert.Single(log.Everything);
        Assert.Equal(
            (
                typeof(StoredPasswordHashRemake).FullName,
                LogLevel.Warning,
                "The stored password hash could not be remade to the current policy; it is tried again at the next sign-in.",
                refusal.ToString()),
            (said.Category, said.Level, said.Text, said.Thrown));
    }

    [Fact]
    public async Task AFailureInRemakingTheHashThatIsNotTheRowRefusingToBeWrittenIsNotCaughtHere()
    {
        InvalidOperationException mistake = new("a made-up mistake in the program");
        var refusing = new RefusingLocalAccount(AccountUnderAWeakerHash(), mistake);

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Service(refusing).LogInAsync(
                new LoginAttempt(FirstCredentials.Username, Password, "a device", Caller),
                Cancel));

        Assert.Same(mistake, thrown);
        Assert.Empty(log.Everything);
    }

    [Fact]
    public async Task ChangingThePasswordEndsEveryOtherDeviceAndLeavesTheOneThatAskedSignedIn()
    {
        Seed();

        AuthSession here = await StartedAsync("this device");
        AuthSession there = await StartedAsync("another device");
        AuthSession elsewhere = await StartedAsync("a third device");

        ServiceResult<int, PasswordRefusal> asked = await ChangeAsync(here, Password, "a replacement password");

        Assert.True(asked.IsSuccess);
        Assert.Equal(2, asked.Data);
        Assert.Equal(SessionStatus.Active, here.StatusAt(Now(), SessionPolicy.Default));
        Assert.Equal(SessionStatus.Revoked, there.StatusAt(Now(), SessionPolicy.Default));
        Assert.Equal(SessionStatus.Revoked, elsewhere.StatusAt(Now(), SessionPolicy.Default));
    }

    [Fact]
    public async Task ThePasswordThatWasSetIsTheOneThatOpensTheAccountAfterwards()
    {
        Seed();

        AuthSession here = await StartedAsync("this device");

        await ChangeAsync(here, Password, "a replacement password");

        Assert.Null((await LogInAsync(FirstCredentials.Username, Password)).Session);
        Assert.NotNull((await LogInAsync(FirstCredentials.Username, "a replacement password")).Session);
    }

    [Fact]
    public async Task TheWrongCurrentPasswordChangesNothingAndEndsNothing()
    {
        Seed();

        AuthSession here = await StartedAsync("this device");
        AuthSession there = await StartedAsync("another device");
        string held = accounts.Account!.PasswordHash.Value;

        ServiceResult<int, PasswordRefusal> asked = await ChangeAsync(here, "not the password", "a replacement password");

        Assert.False(asked.IsSuccess);
        Assert.Equal(PasswordRefusal.WrongPassword, asked.ErrorType);
        Assert.Equal(held, accounts.Account.PasswordHash.Value);
        Assert.Equal(SessionStatus.Active, there.StatusAt(Now(), SessionPolicy.Default));
    }

    [Fact]
    public async Task AReplacementTooShortToBeWorthHashingIsRefusedAndEndsNothing()
    {
        Seed();

        AuthSession here = await StartedAsync("this device");
        AuthSession there = await StartedAsync("another device");

        ServiceResult<int, PasswordRefusal> asked = await ChangeAsync(
            here,
            Password,
            new string('x', LocalAccount.ShortestPassword - 1));

        Assert.False(asked.IsSuccess);
        Assert.Equal(PasswordRefusal.OutOfLength, asked.ErrorType);
        Assert.Equal(SessionStatus.Active, there.StatusAt(Now(), SessionPolicy.Default));
    }

    [Fact]
    public async Task ChangingThePasswordClosesWhatWasAlreadyBeingWatched()
    {
        Seed();

        AuthSession here = await StartedAsync("this device");
        PlaybackTarget target = PlaybackTarget.Recording("7");
        grants.Open(Carrier, here.Subject, target);

        Assert.NotNull(grants.Admit(Carrier, target));

        await ChangeAsync(here, Password, "a replacement long enough");

        Assert.Null(grants.Admit(Carrier, target));
    }

    [Fact(DisplayName = "BR-PV-005: changing the password lets go of the playlists that were open")]
    public async Task ChangingThePasswordLetsGoOfThePlaylistsThatWereOpen()
    {
        Seed();

        AuthSession here = await StartedAsync("this device");
        ILiveViewing seat = (await new LiveFanout(new LiveFanoutSettings()).JoinAsync(Cancel))!;
        IssuedHlsKey issued = playlists.Issue(seat, here.Subject, Watched)!;

        Assert.NotNull(playlists.Find(issued.Key));

        await ChangeAsync(here, Password, "a replacement long enough");

        Assert.Null(playlists.Find(issued.Key));
    }

    private LocalAccountService Held => held ??= Service();

    private LocalAccountService Service() => Service(accounts);

    private LocalAccountService Service(ILocalAccountRepository repository) => Service(repository, hasher);

    private LocalAccountService Service(ILocalAccountRepository repository, IPasswordHasher checking) => new(
        repository,
        sessions,
        new LocalLoginDomainService(repository, checking, new LoginThrottle(LoginRatePolicy.Default, clock)),
        new PasswordChangeDomainService(repository, sessions, checking, clock),
        grants,
        playlists,
        new StoredPasswordHashRemake(
            repository,
            checking,
            PasswordHashPolicy.Default,
            log.For<StoredPasswordHashRemake>()),
        PasswordHashPolicy.Default,
        SessionPolicy.Default,
        clock);

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private LocalAccount AccountUnderAWeakerHash() => LocalAccount.Bootstrap(
        FirstCredentials.Username,
        hasher.Hash(Password, WeakerThanTheCurrentPolicy),
        Now() - LongBeforeThisSignIn);

    private void Seed() => accounts.Account = LocalAccount.Bootstrap(
        FirstCredentials.Username,
        hasher.Hash(Password, PasswordHashPolicy.Default),
        Now());

    private void SeedUnder(PasswordHashPolicy policy) => accounts.Account = LocalAccount.Bootstrap(
        FirstCredentials.Username,
        hasher.Hash(Password, policy),
        Now() - LongBeforeThisSignIn);

    private async Task<LoginOutcome> LogInAsync(string username, string password)
    {
        ServiceResult<LoginOutcome> asked = await Held.LogInAsync(
            new LoginAttempt(username, password, "a device", Caller),
            Cancel);

        return asked.Data!;
    }

    private async Task<AuthSession> StartedAsync(string device)
    {
        ServiceResult<LoginOutcome> asked = await Held.LogInAsync(
            new LoginAttempt(FirstCredentials.Username, Password, device, Caller),
            Cancel);

        return asked.Data!.Session!;
    }

    private Task<ServiceResult<int, PasswordRefusal>> ChangeAsync(
        AuthSession here,
        string current,
        string replacement)
        => Held.ChangePasswordAsync(
            new PasswordChange(here.Subject, here.Handle, current, replacement),
            Cancel);

    private sealed class RefusingLocalAccount(LocalAccount held, Exception refusal) : ILocalAccountRepository
    {
        public int Saves { get; private set; }

        public Task<LocalAccount?> FindAsync(CancellationToken cancellationToken)
            => Task.FromResult<LocalAccount?>(held);

        public Task SaveAsync(LocalAccount account, CancellationToken cancellationToken)
        {
            Saves++;

            throw refusal;
        }
    }

    private sealed class HeldUpPasswordHasher(IPasswordHasher inner) : IPasswordHasher, IDisposable
    {
        private readonly ManualResetEventSlim gate = new(false);

        private int entered;

        public int Entered => Volatile.Read(ref entered);

        public PasswordHash Hash(string password, PasswordHashPolicy policy) => inner.Hash(password, policy);

        public bool Matches(string password, PasswordHash hash)
        {
            Interlocked.Increment(ref entered);
            gate.Wait(TimeSpan.FromSeconds(30));

            return inner.Matches(password, hash);
        }

        public void Release() => gate.Set();

        public async Task UntilAsync(Func<bool> settled)
        {
            using var giveUp = new CancellationTokenSource(TimeSpan.FromSeconds(30));

            while (!settled())
            {
                await Task.Delay(10, giveUp.Token);
            }
        }

        public void Dispose() => gate.Dispose();
    }
}
