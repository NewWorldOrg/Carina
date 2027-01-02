using System.Runtime.Versioning;

using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[SupportedOSPlatform("linux")]
[Trait("Category", "Unit")]
public sealed class SpeechModelBoardTests : IDisposable
{
    private const SpeechModelState Missing = SpeechModelState.Missing;

    private const SpeechModelState Waiting = SpeechModelState.Waiting;

    private const SpeechModelState Downloading = SpeechModelState.Downloading;

    private const SpeechModelState Failed = SpeechModelState.Failed;

    private const SpeechModelState Checking = SpeechModelState.Checking;

    private const SpeechModelState Ready = SpeechModelState.Ready;

    private const SpeechModelState InUse = SpeechModelState.InUse;

    private static readonly SpeechModel First = MadeUpSpeechModels.First;

    private static readonly SpeechModel Second = MadeUpSpeechModels.Second;

    private static readonly SpeechModel Third = MadeUpSpeechModels.Of("third");

    private static readonly SpeechModel InTwo = MadeUpSpeechModels.Of("fourth", parts: ["encoder", "decoder"]);

    private static readonly SpeechModelSetback Unreachable = new(SpeechModelFailure.Unreachable);

    private readonly TempTree tree = new();

    private readonly HandTurnedClock clock = new();

    private readonly ChosenAtOnce told = new();

    private readonly SpeechModelFolder folder;

    private readonly SpeechModelBoard board;

    public SpeechModelBoardTests()
    {
        folder = new SpeechModelFolder(new WordsHearingSettings { Models = tree.Root }, clock, NullLogger<SpeechModelFolder>.Instance);
        board = new SpeechModelBoard(new SpeechModels([First, Second, Third, InTwo]), folder, told);
    }

    public void Dispose() => tree.Dispose();

    [Fact(DisplayName = "BR-CD-039: before anyone looked at the files a model whose file is there is being checked, one without a file is missing, and none is in use")]
    public void BeforeAnyoneLookedAFileThereIsBeingChecked()
    {
        Place(First);

        Assert.Null(board.InUse);
        Assert.Equal([Checking, Missing, Missing, Missing], States());
    }

    [Fact(DisplayName = "BR-CD-039: the model chosen is downloaded by itself while another one stands in for it, takes its place once it came, and the other stays ready")]
    public async Task TheModelChosenIsDownloadedByItself()
    {
        await HoldAsync(Second);
        Look(First);

        Assert.Equal(new SpeechModelInUse(Second, false), board.InUse);
        Assert.Equal([Downloading, InUse, Missing, Missing], States());
        Assert.Equal(0, board.Of(First).Received);

        SpeechModelDownload download = Begin();
        board.Receive(download, 100);
        Assert.Equal((First, new SpeechModelStanding(First, Downloading, 100)), (download.Model, board.Of(First)));

        Finish(download);

        Assert.Equal(new SpeechModelInUse(First, true), board.InUse);
        Assert.Equal([InUse, Ready, Missing, Missing], States());
        Look(First);
        Assert.Null(board.Next());
    }

    [Fact(DisplayName = "BR-CD-039: models asked for are downloaded one at a time in the order they were asked for, the model chosen that nobody asked for after them, and the first in line counts as downloading before it begins")]
    public void ModelsAskedForComeInTheOrderAsked()
    {
        Look(First);
        Assert.Equal(new SpeechModelStanding(Third, Downloading, 0), board.Ask(Third));
        Assert.Equal(new SpeechModelStanding(Second, Waiting), board.Ask(Second));
        Assert.Equal([Waiting, Waiting, Downloading, Missing], States());

        List<SpeechModel> order = [];

        while (board.Next() is { } download)
        {
            order.Add(download.Model);
            Finish(download);
            Look(First);
        }

        Assert.Equal([Third, Second, First], order);
        Assert.Equal([InUse, Ready, Ready, Missing], States());
    }

    [Fact(DisplayName = "BR-CD-039: a model asked for waits for the one chosen that is being downloaded by itself")]
    public void AModelAskedForWaitsForTheOneBeingDownloaded()
    {
        Look(First);
        SpeechModelDownload download = Begin();
        board.Ask(Second);

        Assert.False(download.IsCalledOff);
        Assert.Equal([Downloading, Waiting, Missing, Missing], States());
    }

    [Fact(DisplayName = "BR-CD-039: a model chosen that waits by itself goes before the ones asked for later once it is asked for too")]
    public void AModelThatWaitsByItselfIsAskedForToo()
    {
        Look(First);
        board.Ask(Second);
        SpeechModelDownload second = Begin();
        board.Ask(First);
        board.Ask(Third);
        Finish(second);

        Assert.Equal(First, Begin().Model);
    }

    [Fact(DisplayName = "BR-CD-039: asking wakes whoever downloads")]
    public void AskingWakesWhoeverDownloads()
    {
        board.Ask(Second);

        Assert.True(told.TryTake());
    }

    [Fact(DisplayName = "BR-CD-039: asking for a model that is being downloaded, waits or is ready changes nothing")]
    public async Task AskingAgainChangesNothing()
    {
        await HoldAsync(Third);
        Look(Third);
        board.Ask(First);
        SpeechModelDownload download = Begin();
        board.Receive(download, 100);
        board.Ask(Second);
        board.Ask(InTwo);

        Assert.Equal(new SpeechModelStanding(First, Downloading, 100), board.Ask(First));
        Assert.Equal(new SpeechModelStanding(Second, Waiting), board.Ask(Second));
        Assert.Equal(new SpeechModelStanding(Third, InUse), board.Ask(Third));
        Finish(download);

        foreach (SpeechModel next in new[] { Second, InTwo })
        {
            SpeechModelDownload following = Begin();
            Assert.Equal(next, following.Model);
            Finish(following);
        }

        Assert.Null(board.Next());
    }

    [Fact(DisplayName = "BR-CD-039: a model asked for while its file is being checked is not downloaded once the file is right, and is once it is not")]
    public async Task AModelAskedForWhileItIsBeingCheckedIsDownloadedOnlyWhenWrong()
    {
        Place(First);
        Place(Second);
        Assert.Equal(new SpeechModelStanding(First, Checking), board.Ask(First));
        Assert.Equal(new SpeechModelStanding(Second, Checking), board.Ask(Second));

        await folder.CheckAsync(First, CancellationToken.None);
        File.Delete(tree.Under(Second.Files[0].Name));
        Look(First);

        Assert.Equal([InUse, Downloading, Missing, Missing], States());
        Assert.Equal(Second, Begin().Model);
        Assert.Null(board.Next());
    }

    [Fact(DisplayName = "BR-CD-039: a download called off is missing at once, the next in line moves up, nothing of it is put in place any more, and how it ends is not told")]
    public void ADownloadCalledOffIsMissingAtOnce()
    {
        board.Ask(Second);
        board.Ask(Third);
        SpeechModelDownload download = Begin();
        board.Receive(download, 100);

        Assert.Equal(new SpeechModelStanding(Second, Missing), board.CallOff(Second));
        Assert.True(download.IsCalledOff);
        Assert.Equal(Downloading, board.Of(Third).State);

        PlacePart(Second);
        board.Receive(download, 200);
        board.PutInPlace(download, Second.Files[0]);
        board.End(download, new SpeechModelPutOff(Unreachable, clock.GetUtcNow()));

        Assert.False(File.Exists(tree.Under(Second.Files[0].Name)));
        Assert.Equal(Missing, board.Of(Second).State);
    }

    [Fact(DisplayName = "BR-CD-039: a model called off and asked for again before the download has stopped is next in line, and is downloaded once that one ended")]
    public void AModelAskedForRightAfterItWasCalledOffIsNotLost()
    {
        board.Ask(Second);
        SpeechModelDownload stopping = Begin();
        board.Receive(stopping, 100);
        board.CallOff(Second);

        Assert.Equal(new SpeechModelStanding(Second, Downloading, 0), board.Ask(Second));
        board.Receive(stopping, 200);
        Assert.Equal(0, board.Of(Second).Received);
        board.End(stopping);

        SpeechModelDownload again = Begin();
        Assert.Equal((Second, false), (again.Model, again.IsCalledOff));
        Finish(again);
        Assert.Equal(Ready, board.Of(Second).State);
    }

    [Fact(DisplayName = "BR-CD-039: a model called off once its last file was put in place stays ready, and is still downloaded by itself when its file is lost later")]
    public void AModelCalledOffOnceItCameStaysReady()
    {
        Look(First);
        SpeechModelDownload download = Begin();
        PlacePart(First);
        board.PutInPlace(download, First.Files[0]);

        Assert.Equal(new SpeechModelStanding(First, InUse), board.CallOff(First));
        Assert.False(download.IsCalledOff);
        board.End(download);

        File.Delete(tree.Under(First.Files[0].Name));
        Look(First);
        Assert.Equal(Downloading, board.Of(First).State);
    }

    [Fact(DisplayName = "BR-CD-039: a download whose last file was put in place no longer counts as going: the next in line moves up, and the model is deleted, missing at once, and takes its place in line when it is asked for again")]
    public void ADownloadThatHasComeNoLongerCountsAsGoing()
    {
        board.Ask(InTwo);
        board.Ask(Third);
        SpeechModelDownload download = Begin();
        PlacePart(InTwo);
        board.PutInPlace(download, InTwo.Files[0]);
        Assert.Equal([Missing, Missing, Waiting, Downloading], States());
        board.PutInPlace(download, InTwo.Files[1]);
        Assert.Equal([Missing, Missing, Downloading, Ready], States());

        Assert.Null(board.Delete(InTwo));
        Assert.Equal(new SpeechModelStanding(InTwo, Missing), board.Of(InTwo));
        Assert.Equal(new SpeechModelStanding(InTwo, Waiting), board.Ask(InTwo));
        PlacePart(InTwo);
        Assert.Null(board.PutInPlace(download, InTwo.Files[0]));
        Assert.False(board.End(download));

        Assert.Equal(Third, Begin().Model);
        Assert.Equal(Waiting, board.Of(InTwo).State);
    }

    [Fact(DisplayName = "BR-CD-039: a model whose files were put back by hand during its download is ready, and once it is deleted nothing of that download comes any more")]
    public async Task AModelPutBackByHandDuringItsDownloadIsDeleted()
    {
        await HoldAsync(Second);
        string file = tree.Under(Second.Files[0].Name);
        File.Move(file, tree.Under("kept elsewhere.bin"));
        board.Ask(Second);
        SpeechModelDownload download = Begin();
        File.Move(tree.Under("kept elsewhere.bin"), file);
        Assert.Equal(Ready, board.Of(Second).State);

        Assert.Null(board.Delete(Second));
        Assert.Equal(new SpeechModelStanding(Second, Missing), board.Of(Second));
        PlacePart(Second);
        Assert.Null(board.PutInPlace(download, Second.Files[0]));
        Assert.Equal(new SpeechModelStanding(Second, Downloading, 0), board.Ask(Second));
    }

    [Fact(DisplayName = "BR-CD-039: a model of two files called off after the first stays missing, keeps that file, and takes up no more")]
    public void AModelCalledOffBetweenItsFilesIsMissing()
    {
        board.Ask(InTwo);
        SpeechModelDownload download = Begin();
        PlacePart(InTwo);
        board.PutInPlace(download, InTwo.Files[0]);
        Assert.Equal(Downloading, board.Of(InTwo).State);
        board.CallOff(InTwo);
        board.PutInPlace(download, InTwo.Files[1]);
        board.End(download);

        Assert.Equal(Missing, board.Of(InTwo).State);
        Assert.Equal((SpeechModelFiles.Checked, SpeechModelFiles.Missing), (folder.StandingOf(InTwo.Files[0]), folder.StandingOf(InTwo.Files[1])));
    }

    [Fact(DisplayName = "BR-CD-039: a model that waits is taken out of line when it is called off, the others keep their places, and one that neither waits nor is downloaded is left as it stands")]
    public async Task AModelThatWaitsIsTakenOutOfLine()
    {
        await HoldAsync(First);
        Look(First);
        board.Ask(InTwo);
        board.Ask(Second);
        board.Ask(Third);

        Assert.Equal(new SpeechModelStanding(Second, Missing), board.CallOff(Second));
        Assert.Equal(new SpeechModelStanding(Second, Missing), board.CallOff(Second));
        Assert.Equal(new SpeechModelStanding(First, InUse), board.CallOff(First));

        SpeechModelDownload download = Begin();
        Assert.Equal(InTwo, download.Model);
        board.End(download, new SpeechModelPutOff(Unreachable, clock.GetUtcNow()));
        Assert.Equal(new SpeechModelStanding(InTwo, Failed, null, Unreachable), board.CallOff(InTwo));
        Assert.Equal(Third, Begin().Model);
    }

    [Theory(DisplayName = "BR-CD-039: once the model chosen was called off it is not downloaded by itself any more, whether it was begun, waited or was asked for, until it is asked for")]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void TheModelChosenCalledOffIsNotDownloadedByItself(bool begun, bool askedFor)
    {
        Look(First);

        if (askedFor)
        {
            board.Ask(First);
        }

        SpeechModelDownload? download = begun ? Begin() : null;
        Assert.Equal(new SpeechModelStanding(First, Missing), board.CallOff(First));

        if (download is not null)
        {
            board.End(download);
        }

        clock.Turn(TimeSpan.FromDays(30));
        Look(First);
        Assert.Equal(Missing, board.Of(First).State);
        Assert.Null(board.Next());

        board.Ask(First);
        SpeechModelDownload again = Begin();
        board.End(again, new SpeechModelPutOff(Unreachable, clock.GetUtcNow().AddHours(1)));
        clock.Turn(TimeSpan.FromHours(1));
        Look(First);
        Assert.Equal(First, Begin().Model);
    }

    [Fact(DisplayName = "BR-CD-039: a model called off before anyone looked at what is chosen is not downloaded by itself either")]
    public void AModelCalledOffBeforeTheFirstLookIsNotDownloadedByItself()
    {
        board.Ask(First);
        board.CallOff(First);
        Look(First);

        Assert.Equal([Missing, Missing, Missing, Missing], States());
    }

    [Fact(DisplayName = "BR-CD-039: the model chosen that failed says why and is in line again by itself once its time has come")]
    public void TheModelChosenThatFailedIsTriedAgainByItself()
    {
        SpeechModelSetback setback = new(SpeechModelFailure.NoSpace, 4096);
        Look(First);
        board.End(Begin(), new SpeechModelPutOff(setback, clock.GetUtcNow().AddHours(1)));
        Look(First);
        Assert.Equal(new SpeechModelStanding(First, Failed, null, setback), board.Of(First));

        clock.Turn(TimeSpan.FromMinutes(59));
        Look(First);
        Assert.Null(board.Next());

        clock.Turn(TimeSpan.FromMinutes(1));
        Look(First);
        Assert.Equal(new SpeechModelStanding(First, Downloading, 0), board.Of(First));
        Assert.Equal(First, Begin().Model);
    }

    [Fact(DisplayName = "BR-CD-039: a model that failed and is not the one chosen says why until it is asked for again, however long that takes")]
    public async Task AModelOnlyAskedForThatFailedWaitsToBeAskedForAgain()
    {
        await HoldAsync(First);
        Look(First);
        board.Ask(Second);
        board.End(Begin(), new SpeechModelPutOff(Unreachable, clock.GetUtcNow().AddHours(1)));

        clock.Turn(TimeSpan.FromDays(30));
        Look(First);
        Assert.Equal(new SpeechModelStanding(Second, Failed, null, Unreachable), board.Of(Second));
        Assert.Null(board.Next());

        Assert.Equal(new SpeechModelStanding(Second, Downloading, 0), board.Ask(Second));
        Assert.Equal(Second, Begin().Model);
    }

    [Fact(DisplayName = "BR-CD-039: a failure is news the first time, when it is another than the last, and after the model was asked for again")]
    public void AFailureIsNewsOnce()
    {
        SpeechModelPutOff unreachable = new(Unreachable, clock.GetUtcNow());
        SpeechModelPutOff damaged = new(new SpeechModelSetback(SpeechModelFailure.Damaged), clock.GetUtcNow());
        List<bool> news = [];

        foreach (SpeechModelPutOff putOff in new[] { unreachable, unreachable, damaged, damaged })
        {
            Look(First);
            news.Add(board.End(Begin(), putOff));
        }

        board.Ask(First);
        news.Add(board.End(Begin(), damaged));

        Assert.Equal([true, false, true, false, true], news);
    }

    [Fact(DisplayName = "BR-CD-039: a model whose file was put in by hand leaves the line and is no longer said to have failed")]
    public async Task AModelPutInByHandLeavesTheLine()
    {
        Look(First);
        board.End(Begin(), new SpeechModelPutOff(Unreachable, clock.GetUtcNow().AddHours(1)));
        board.Ask(Second);
        await HoldAsync(First);
        await HoldAsync(Second);
        Look(First);

        Assert.Equal([InUse, Ready, Missing, Missing], States());
        Assert.Null(board.Next());

        File.Delete(tree.Under(First.Files[0].Name));
        File.Delete(tree.Under(Second.Files[0].Name));
        Look(First);
        Assert.Equal([Downloading, Missing, Missing, Missing], States());
    }

    [Fact(DisplayName = "BR-CD-039: choosing another model lets the download of the one before go on, and takes one that only waited by itself out of line")]
    public async Task ChoosingAnotherLetsADownloadGoOn()
    {
        await HoldAsync(Second);
        Look(First);
        SpeechModelDownload download = Begin();
        board.Choose(Second);

        Assert.Equal((false, new SpeechModelInUse(Second, true)), (download.IsCalledOff, board.InUse));
        Assert.Equal([Downloading, InUse, Missing, Missing], States());

        board.CallOff(First);
        board.End(download);
        board.Ask(Third);
        Begin();
        File.Delete(tree.Under(Second.Files[0].Name));
        Look(Second);
        Assert.Equal([Missing, Waiting, Downloading, Missing], States());

        await HoldAsync(First);
        board.Choose(First);
        Assert.Equal([InUse, Missing, Downloading, Missing], States());
    }

    [Fact(DisplayName = "BR-CD-039: a model being downloaded and one that waits are kept, each with the reason, and every other is deleted")]
    public async Task AModelBeingDownloadedOrInLineIsKept()
    {
        await HoldAsync(Second);
        await HoldAsync(Third);
        Look(First);
        board.Ask(InTwo);

        Assert.Equal(SpeechModelRefusal.Waiting, board.Delete(First));
        Assert.Equal(SpeechModelRefusal.Downloading, board.Delete(InTwo));
        Assert.Null(board.Delete(Third));
        Assert.Null(board.Delete(Third));

        SpeechModelDownload download = Begin();
        Assert.Equal(SpeechModelRefusal.Downloading, board.Delete(InTwo));
        board.Ask(Third);
        Assert.Equal(SpeechModelRefusal.Waiting, board.Delete(Third));
        board.CallOff(InTwo);
        Assert.Null(board.Delete(InTwo));
        board.End(download);

        Assert.Equal([Second.Files[0].Name], Files());
    }

    [Fact(DisplayName = "BR-CD-039: how a model stands is told by the choice handed in, whatever was last read: the one just left behind is ready, and what hears no longer counts it as in use")]
    public async Task HowAModelStandsIsToldByTheChoiceHandedIn()
    {
        await HoldAsync(First);
        await HoldAsync(Second);
        Look(First);

        Assert.Equal(new SpeechModelStanding(First, Ready), board.Of(First, Second));
        Assert.Equal(new SpeechModelInUse(Second, true), board.InUse);
    }

    [Fact(DisplayName = "BR-CD-039: the model just left behind that only waited by itself is missing by the choice handed in")]
    public void AModelThatWaitedByItselfIsMissingByTheChoiceHandedIn()
    {
        Look(First);
        board.Ask(Third);
        Assert.Equal(Waiting, board.Of(First).State);

        Assert.Equal(new SpeechModelStanding(First, Missing), board.Of(First, Second));
    }

    [Fact(DisplayName = "BR-CD-039: a model whose file is still being checked is deleted as well, unless it is in line too")]
    public void AModelStillBeingCheckedIsDeletedUnlessInLine()
    {
        Place(Second);
        Place(Third);
        board.Ask(Third);

        Assert.Equal([Missing, Checking, Checking, Missing], States());
        Assert.Null(board.Delete(Second));
        Assert.Equal(SpeechModelRefusal.Waiting, board.Delete(Third));
        Assert.Equal([Third.Files[0].Name], Files());
    }

    [Fact(DisplayName = "BR-CD-039: a model that failed is missing once it is deleted, and the file of it that had come is gone")]
    public void AModelThatFailedIsMissingOnceItIsDeleted()
    {
        board.Ask(InTwo);
        SpeechModelDownload download = Begin();
        PlacePart(InTwo);
        board.PutInPlace(download, InTwo.Files[0]);
        board.End(download, new SpeechModelPutOff(Unreachable, clock.GetUtcNow()));
        Assert.Equal(Failed, board.Of(InTwo).State);

        Assert.Null(board.Delete(InTwo));

        Assert.Equal(Missing, board.Of(InTwo).State);
        Assert.Equal([InTwo.Files[1].Name + SpeechModelFolder.PartExtension], Files());
    }

    [Fact(DisplayName = "BR-CD-039: a model whose file cannot be deleted says so and stays ready")]
    public async Task AModelThatCannotBeDeletedStaysReady()
    {
        await HoldAsync(First);
        await HoldAsync(Second);
        Look(First);
        File.SetUnixFileMode(tree.Root, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        SpeechModelRefusal? refusal = board.Delete(Second);
        SpeechModelState after = board.Of(Second).State;
        File.SetUnixFileMode(tree.Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Assert.Equal(Environment.IsPrivilegedProcess ? (null, Missing) : (SpeechModelRefusal.NotDeleted, Ready), (refusal, after));
    }

    private SpeechModelState[] States()
    {
        Assert.Equal(board.Read(), board.Read().Select(standing => board.Of(standing.Model)));

        return [.. board.Read().Select(standing => standing.State)];
    }

    private string[] Files() => [.. Directory.EnumerateFiles(tree.Root).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];

    private SpeechModelDownload Begin()
    {
        SpeechModelDownload? download = board.Next();

        Assert.NotNull(download);

        return download;
    }

    private void Look(SpeechModel chosen)
    {
        board.Choose(chosen);
        board.TakeStock(clock.GetUtcNow());
    }

    private void Finish(SpeechModelDownload download)
    {
        PlacePart(download.Model);

        foreach (SpeechModelFile file in download.Model.Files)
        {
            Assert.Equal(SpeechModelFetched.Whole, board.PutInPlace(download, file));
        }

        board.End(download);
    }

    private void Place(SpeechModel model) => Place(model, string.Empty);

    private void PlacePart(SpeechModel model) => Place(model, SpeechModelFolder.PartExtension);

    private void Place(SpeechModel model, string extension)
    {
        foreach (SpeechModelFile file in model.Files)
        {
            tree.Holding(file.Name + extension, MadeUpSpeechModels.Content(file.Name));
        }
    }

    private async Task HoldAsync(SpeechModel model)
    {
        Place(model);
        await folder.CheckAsync(model, CancellationToken.None);
    }
}
