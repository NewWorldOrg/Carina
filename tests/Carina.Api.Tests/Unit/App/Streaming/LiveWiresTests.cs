using Carina.Api.Live;
using Carina.Api.Tests.Support;
using Carina.Domain.Auth;
using Carina.Domain.Channels;
using Carina.Domain.Streaming;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

using SessionId = Puppis.Contracts.SessionId;

namespace Carina.Api.Tests.Unit.App.Streaming;

[Trait("Category", "Unit")]
public sealed class LiveWiresTests
{
    private static readonly LiveWireId Left = new("00112233445566778899aabbccddeeff");

    private static readonly LiveWireId Unknown = new("ffeeddccbbaa99887766554433221100");

    private static readonly Subject Viewer = new("viewer");

    private static readonly LiveSessionKey Watched = new(new NetworkId(32736), new ServiceId(1024), LiveProfile.Hd30);

    private static readonly LiveChannelKey Elsewhere = new(new NetworkId(32736), new ServiceId(1032));

    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(1);

    private readonly HandTurnedClock clock = new();

    private readonly SeatingAt sessions = new(new HeldLiveSource());

    private readonly RecordedStartup said = new();

    private readonly LiveWires wires;

    public LiveWiresTests()
    {
        wires = new LiveWires(
            new LiveSessionSettings(linger: Linger, longestWaitForTheSessionLeftToStop: LongestWait),
            clock,
            said.For<LiveWires>());
    }

    [Fact]
    public async Task ReplacingAWireStillOpenClosesItAndThenStopsTheSessionItWasOn()
    {
        using LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);

        held.Seated(Watched);

        Task replacing = wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None);

        Assert.True(held.Token.IsCancellationRequested);
        Assert.True(held.Replaced);
        Assert.Empty(sessions.Stopping);
        Assert.False(replacing.IsCompleted, "the session is not stopped while the wire is still on it");

        held.Dispose();

        await replacing.WaitAsync(Eventually.Patience);

        Assert.Equal([Watched], sessions.Stopping);
    }

    [Fact]
    public async Task ReplacingAWireThatHasAlreadyGoneStopsTheSessionItWasOn()
    {
        LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);

        held.Seated(Watched);
        held.Dispose();

        await wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Equal([Watched], sessions.Stopping);
        Assert.False(held.Replaced);
    }

    [Fact]
    public async Task ReplacingAWireHandsBackTheDriverSessionTheStoppedSessionLetGo()
    {
        LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);
        SessionId letGo = SessionId.Parse("live-left");

        held.Seated(Watched);
        held.Dispose();
        sessions.LetGoOnTheDriver = letGo;

        SessionId? replaced = await wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None)
            .WaitAsync(Eventually.Patience);

        Assert.Equal(letGo, replaced);
    }

    [Fact]
    public async Task ReplacingAWireNobodyHeldStopsNothing()
    {
        using LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);

        held.Seated(Watched);

        await wires.ReplaceAsync(Unknown, Viewer, Elsewhere, sessions, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Empty(sessions.Stopping);
        Assert.False(held.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task ReplacingAWireSomebodyElseHoldsStopsNothingAndLeavesItOpen()
    {
        using LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);

        held.Seated(Watched);

        await wires.ReplaceAsync(Left, new Subject("somebody else"), Elsewhere, sessions, CancellationToken.None)
            .WaitAsync(Eventually.Patience);

        Assert.Empty(sessions.Stopping);
        Assert.False(held.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task ReplacingAWireWithOneOnTheSameChannelClosesItAndLeavesTheSessionToItsLinger()
    {
        LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);

        held.Seated(Watched);

        Task replacing = wires.ReplaceAsync(Left, Viewer, new LiveChannelKey(Watched.Network, Watched.Service), sessions, CancellationToken.None);

        Assert.True(held.Token.IsCancellationRequested);

        held.Dispose();

        await replacing.WaitAsync(Eventually.Patience);

        Assert.Empty(sessions.Stopping);
    }

    [Fact]
    public async Task AWireIsReplacedOnceAndNotAgain()
    {
        LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);

        held.Seated(Watched);
        held.Dispose();

        await wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None).WaitAsync(Eventually.Patience);
        await wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Equal([Watched], sessions.Stopping);
    }

    [Fact]
    public async Task AWireGoneLongerThanTheLingerIsForgotten()
    {
        LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);

        held.Seated(Watched);
        held.Dispose();

        clock.Turn(Linger + TimeSpan.FromMilliseconds(1));

        await wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Empty(sessions.Stopping);
    }

    [Fact]
    public async Task AWireReplacedBeforeItWasSeatedStopsNothing()
    {
        LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);

        held.Dispose();

        await wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Empty(sessions.Stopping);
    }

    [Fact]
    public async Task ASecondWireClaimingTheIdOfOneStillOpenIsNotTheOneReplaced()
    {
        using LiveWires.Held first = wires.Hold(Left, Viewer, CancellationToken.None);
        using LiveWires.Held second = wires.Hold(Left, Viewer, CancellationToken.None);

        first.Seated(Watched);
        second.Seated(Watched.Taking(SoundPlacement.WholeStream(1)));

        Task replacing = wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None);

        Assert.True(first.Token.IsCancellationRequested);
        Assert.False(second.Token.IsCancellationRequested);

        first.Dispose();

        await replacing.WaitAsync(Eventually.Patience);

        Assert.Equal([Watched], sessions.Stopping);
    }

    [Fact]
    public async Task AWireNamingNoIdIsNeverReplaced()
    {
        using LiveWires.Held held = wires.Hold(null, Viewer, CancellationToken.None);

        held.Seated(Watched);

        await wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.False(held.Token.IsCancellationRequested);
        Assert.Empty(sessions.Stopping);
    }

    [Fact]
    public async Task AWireThatDoesNotGoWithinTheLongestWaitIsLeftAndNothingIsStopped()
    {
        using LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);

        held.Seated(Watched);

        Task<SessionId?> replacing = wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None);

        clock.Turn(LongestWait);

        Assert.Null(await replacing.WaitAsync(Eventually.Patience));
        Assert.Empty(sessions.Stopping);
    }

    [Fact(DisplayName = "a wire that does not close within the longest wait leaves one warning naming the wire, what it was on, the limit and that it had not closed")]
    public async Task AWireThatDoesNotGoWithinTheLongestWaitIsSaidAsAWarning()
    {
        using LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);

        held.Seated(Watched);

        Task<SessionId?> replacing = wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None);

        clock.Turn(LongestWait);
        await replacing.WaitAsync(Eventually.Patience);

        SaidLine told = Assert.Single(said.Everything);
        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Empty(told.Thrown);
        Assert.Equal(Left.Value, told.Only("Wire"));
        Assert.Equal(Watched.ToString(), told.Only("Key"));
        Assert.Equal(LongestWait.ToString(), told.Only("Limit"));
        Assert.Equal(bool.FalseString, told.Only("Closed"));
    }

    [Fact(DisplayName = "a session left that does not stop within the longest wait leaves one warning that says the wire itself had closed")]
    public async Task ASessionThatDoesNotStopWithinTheLongestWaitIsSaidAsAWarning()
    {
        LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);

        held.Seated(Watched);
        held.Dispose();
        sessions.StoppingHeld = never;

        Task<SessionId?> replacing = wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None);

        await Eventually.Happens(() => sessions.Stopping.Count is 1, "the session left is asked to stop");
        clock.Turn(LongestWait);
        await replacing.WaitAsync(Eventually.Patience);

        SaidLine told = Assert.Single(said.Everything);
        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal(Left.Value, told.Only("Wire"));
        Assert.Equal(bool.TrueString, told.Only("Closed"));
    }

    [Fact(DisplayName = "a stop of the session left that is called off before the longest wait has passed is not said to have run out of time")]
    public async Task AStopCalledOffBeforeTheLongestWaitIsNotSaidToHaveRunOutOfTime()
    {
        LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);
        TaskCompletionSource calledOff = new(TaskCreationOptions.RunContinuationsAsynchronously);

        held.Seated(Watched);
        held.Dispose();
        calledOff.SetCanceled();
        sessions.StoppingHeld = calledOff;

        Assert.Null(await wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None).WaitAsync(Eventually.Patience));

        SaidLine told = Assert.Single(said.Everything);
        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Contains("was called off before", told.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("had not closed", told.Text, StringComparison.Ordinal);
        Assert.Equal(Left.Value, told.Only("Wire"));
        Assert.Equal(Watched.ToString(), told.Only("Key"));
        Assert.Equal(LongestWait.ToString(), told.Only("Limit"));
    }

    [Fact(DisplayName = "replacing a wire that closes and whose session stops in time says nothing, and so does the asking wire being cancelled")]
    public async Task AReplacingThatGoesAsMeantSaysNothing()
    {
        LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);
        using LiveWires.Held other = wires.Hold(Unknown, Viewer, CancellationToken.None);
        using CancellationTokenSource asking = new();

        held.Seated(Watched);
        held.Dispose();
        other.Seated(Watched);

        await wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None);
        Task cancelled = wires.ReplaceAsync(Unknown, Viewer, Elsewhere, sessions, asking.Token);
        await asking.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(Eventually.Patience));

        Assert.Empty(said.Everything);
    }

    [Fact]
    public async Task ASessionThatDoesNotStopWithinTheLongestWaitIsLeftToStopOnItsOwn()
    {
        LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);

        held.Seated(Watched);
        held.Dispose();
        sessions.StoppingHeld = never;
        sessions.LetGoOnTheDriver = SessionId.Parse("live-left");

        Task<SessionId?> replacing = wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, CancellationToken.None);

        await Eventually.Happens(() => sessions.Stopping.Count is 1, "the session left is asked to stop");

        Assert.False(replacing.IsCompleted);

        clock.Turn(LongestWait);

        Assert.Null(await replacing.WaitAsync(Eventually.Patience));
    }

    [Fact]
    public async Task TheWireAskingBeingCancelledEndsTheWaitAsCancelled()
    {
        using LiveWires.Held held = wires.Hold(Left, Viewer, CancellationToken.None);
        using CancellationTokenSource asking = new();

        held.Seated(Watched);

        Task replacing = wires.ReplaceAsync(Left, Viewer, Elsewhere, sessions, asking.Token);

        await asking.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => replacing.WaitAsync(Eventually.Patience));
    }

    [Fact]
    public void AWireClosedByTheRequestItCameOnIsNotSaidToBeReplaced()
    {
        using CancellationTokenSource request = new();
        using LiveWires.Held held = wires.Hold(Left, Viewer, request.Token);

        request.Cancel();

        Assert.True(held.Token.IsCancellationRequested);
        Assert.False(held.Replaced);
    }
}
