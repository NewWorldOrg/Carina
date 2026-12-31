using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class SpeechModelBoardTests : IDisposable
{
    private static readonly SpeechModel First = MadeUpSpeechModels.First;

    private static readonly SpeechModel Second = MadeUpSpeechModels.Second;

    private readonly TempTree tree = new();

    private readonly ChosenAtOnce told = new();

    private readonly SpeechModelFolder folder;

    private readonly SpeechModelBoard board;

    public SpeechModelBoardTests()
    {
        folder = new SpeechModelFolder(new WordsHearingSettings { Models = tree.Root }, new HandTurnedClock(), NullLogger<SpeechModelFolder>.Instance);
        board = new SpeechModelBoard(new SpeechModels([First, Second]), folder, told);
    }

    public void Dispose() => tree.Dispose();

    [Fact(DisplayName = "BR-CD-039: before anyone looked at the files every model stands idle and none is in use, whatever the folder holds")]
    public async Task BeforeAnyoneLookedNoneIsInUse()
    {
        await HoldAsync(First);

        Assert.Null(board.InUse);
        Assert.Equal([(First, SpeechModelState.Idle), (Second, SpeechModelState.Idle)], States());
    }

    [Fact(DisplayName = "BR-CD-039: the model chosen is downloaded while the other is in use, and then takes its place")]
    public async Task TheModelChosenIsDownloadedWhileTheOtherIsInUse()
    {
        await HoldAsync(First);
        board.Choose(Second);
        board.Receive(100);

        Assert.Equal(new SpeechModelInUse(First, false), board.InUse);
        Assert.Equal([new SpeechModelStanding(First, SpeechModelState.InUse), new SpeechModelStanding(Second, SpeechModelState.Downloading, 100)], board.Read());

        await HoldAsync(Second);
        board.End();

        Assert.Equal(new SpeechModelInUse(Second, true), board.InUse);
        Assert.Equal([(First, SpeechModelState.Idle), (Second, SpeechModelState.InUse)], States());
    }

    [Fact(DisplayName = "BR-CD-039: a download that failed says why until it is tried again")]
    public void ADownloadThatFailedSaysWhy()
    {
        SpeechModelSetback setback = new(SpeechModelFailure.NoSpace, 4096);
        board.Choose(Second);
        board.Receive(100);
        board.End(setback);

        Assert.Equal(new SpeechModelStanding(Second, SpeechModelState.Failed, null, setback), board.Read()[1]);
        Assert.False(board.Choose(Second));
        Assert.Equal(SpeechModelState.Failed, board.Read()[1].State);

        board.Receive(0);

        Assert.Equal(new SpeechModelStanding(Second, SpeechModelState.Downloading, 0), board.Read()[1]);
    }

    [Fact(DisplayName = "BR-CD-039: asking for another look wakes whoever downloads and forgets how the last download failed, and leaves one that goes on as it is")]
    public void AskingForAnotherLookForgetsTheFailure()
    {
        board.Choose(Second);
        board.End(new SpeechModelSetback(SpeechModelFailure.Unreachable));
        board.LookAgain();

        Assert.Equal(new SpeechModelStanding(Second, SpeechModelState.Idle), board.Read()[1]);
        Assert.True(told.TryTake());

        board.Receive(100);
        board.LookAgain();

        Assert.Equal(new SpeechModelStanding(Second, SpeechModelState.Downloading, 100), board.Read()[1]);
    }

    [Fact(DisplayName = "BR-CD-039: choosing another model forgets how the last one failed")]
    public void ChoosingAnotherForgetsTheFailure()
    {
        board.Choose(Second);
        board.End(new SpeechModelSetback(SpeechModelFailure.Damaged));

        Assert.True(board.Choose(First));
        Assert.True(board.Choose(Second));
        Assert.Equal([(First, SpeechModelState.Idle), (Second, SpeechModelState.Idle)], States());
    }

    private (SpeechModel, SpeechModelState)[] States() => [.. board.Read().Select(standing => (standing.Model, standing.State))];

    private async Task HoldAsync(SpeechModel model)
    {
        tree.Holding(model.Files[0].Name, MadeUpSpeechModels.Content(model.Files[0].Name));
        await folder.CheckAsync(model, CancellationToken.None);
    }
}
