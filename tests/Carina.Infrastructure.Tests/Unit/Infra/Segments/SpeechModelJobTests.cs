using System.Runtime.Versioning;

using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[SupportedOSPlatform("linux")]
[Trait("Category", "Unit")]
public sealed class SpeechModelJobTests : IAsyncLifetime
{
    private const string First = "first-model.bin";

    private const string Second = "second-model.bin";

    private const string Third = "third-model.bin";

    private const long Spare = 256L * 1024 * 1024;

    private static readonly long Size = MadeUpSpeechModels.First.Bytes;

    private readonly SpeechModelHarness harness = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await harness.DisposeAsync();

    [Fact(DisplayName = "BR-CD-039: while nobody has chosen, the standard model is downloaded into the folder by itself and is in use, and no other is downloaded")]
    public async Task TheStandardModelIsDownloaded()
    {
        await using SpeechModelRun run = harness.Start();

        Assert.True(await run.LookAsync());
        Assert.False(await run.LookAsync());

        Assert.Equal("first", run.InUse);
        Assert.Equal([SpeechModelState.InUse, SpeechModelState.Missing, SpeechModelState.Missing], run.States);
        Assert.Equal([First], harness.Files);
        Assert.Equal([First], harness.Asked);
        Assert.Equal(MadeUpSpeechModels.Content(First), await File.ReadAllBytesAsync(Path.Combine(harness.Path, First)));
    }

    [Fact(DisplayName = "BR-CD-039: a file put into the folder by hand is checked and used without asking for anything")]
    public async Task AFilePutByHandIsUsed()
    {
        harness.Holding(First);
        await using SpeechModelRun run = harness.Start();

        await run.LookAsync();
        await run.LookAsync();

        Assert.Equal("first", run.InUse);
        Assert.Empty(harness.Asked);
    }

    [Fact(DisplayName = "BR-CD-039: a file of the model that holds something else is deleted and downloaded again")]
    public async Task AWrongFileIsDownloadedAgain()
    {
        harness.Holding(First, firstBytes: 100);
        await using SpeechModelRun run = harness.Start();

        await run.LookAsync();

        Assert.Equal("first", run.InUse);
        Assert.Equal([First], harness.Asked);
        Assert.Equal(MadeUpSpeechModels.Content(First), await File.ReadAllBytesAsync(Path.Combine(harness.Path, First)));
    }

    [Fact(DisplayName = "BR-CD-039: a file being copied in by hand while the host cannot be reached is never deleted, and is used as soon as the whole of it is there")]
    public async Task AFileBeingCopiedInByHandIsUsedOnceWhole()
    {
        await using SpeechModelRun run = harness.Start();
        harness.Server.Answer = Unreachable;
        await run.LookAsync();

        foreach (int copied in new[] { 100, 200, 300 })
        {
            harness.Holding(First, copied, TimeSpan.FromSeconds(1));
            await AfterAsync(run, TimeSpan.FromMinutes(1), asked: 1);
            Assert.Equal((copied, SpeechModelState.Failed), (new FileInfo(Path.Combine(harness.Path, First)).Length, run.Of("first").State));
        }

        harness.Holding(First, ago: TimeSpan.Zero);
        await AfterAsync(run, TimeSpan.FromMinutes(1), asked: 1);

        Assert.Equal("first", run.InUse);
        Assert.Empty(harness.FolderLog.Lines);
    }

    [Fact(DisplayName = "BR-CD-039: a file still being copied in does not keep the model from being downloaded, and what was downloaded takes its place")]
    public async Task AFileStillBeingCopiedDoesNotKeepTheModelFromComing()
    {
        harness.Holding(First, firstBytes: 100, ago: TimeSpan.Zero);
        await using SpeechModelRun run = harness.Start();

        await run.LookAsync();

        Assert.Equal("first", run.InUse);
        Assert.Equal(MadeUpSpeechModels.Content(First), await File.ReadAllBytesAsync(Path.Combine(harness.Path, First)));
    }

    [Fact(DisplayName = "BR-CD-039: a model asked for is downloaded while the one chosen stays in use, and going to it and back, with the app started again in between, downloads nothing more and deletes nothing")]
    public async Task GoingToAnotherModelAndBack()
    {
        await using (SpeechModelRun run = harness.Start())
        {
            await run.SettleAsync();
            run.Ask("second");
            TaskCompletionSource<string?> meanwhile = InUseWhileDownloading(run);
            await run.SettleAsync();
            Assert.Equal(("first", "first"), (await meanwhile.Task.WaitAsync(Eventually.Patience), run.InUse));

            await run.ChooseAsync("second");
            await run.SettleAsync();
            Assert.Equal("second", run.InUse);
        }

        await using SpeechModelRun again = harness.Start();
        Assert.Null(again.InUse);
        await again.SettleAsync();
        Assert.Equal("second", again.InUse);

        await again.ChooseAsync("first");
        await again.SettleAsync();
        Assert.Equal("first", again.InUse);
        Assert.Equal([First, Second], harness.Files);
        Assert.Equal([First, Second], harness.Asked);
    }

    public static TheoryData<string, string[], string[], string?> WhereTheAppStopped => new()
    {
        { "before the download", ["first-encoder.bin", "first-decoder.bin"], ["second-encoder.bin", "second-decoder.bin"], "first meanwhile" },
        { "with the part of the first file begun", ["first-encoder.bin", "first-decoder.bin", "second-encoder.bin.part"], ["second-encoder.bin", "second-decoder.bin"], "first meanwhile" },
        { "with the first file in place", ["first-encoder.bin", "first-decoder.bin", "second-encoder.bin"], ["second-decoder.bin"], "first meanwhile" },
        { "with the first file in place and the part of the second begun", ["first-encoder.bin", "first-decoder.bin", "second-encoder.bin", "second-decoder.bin.part"], ["second-decoder.bin"], "first meanwhile" },
        { "with both files in place and the other model still there", ["first-encoder.bin", "first-decoder.bin", "second-encoder.bin", "second-decoder.bin"], [], null },
        { "with the other model half deleted", ["first-decoder.bin", "second-encoder.bin", "second-decoder.bin"], [], null },
        { "with the other model deleted", ["second-encoder.bin", "second-decoder.bin"], [], null },
        { "with nothing left of either", ["second-encoder.bin.part"], ["second-encoder.bin", "second-decoder.bin"], null },
    };

    [Theory(DisplayName = "BR-CD-039: wherever the app stopped on the way to the model chosen, starting it again ends with that model in use, no part left and the files of the other as they were, asking only for the files not there")]
    [MemberData(nameof(WhereTheAppStopped))]
    public async Task WhereverTheAppStoppedItEndsTheSameWay(string stopped, string[] left, string[] asked, string? meanwhile)
    {
        await using SpeechModelHarness two = new("encoder", "decoder");
        await two.ChooseAsync("second");

        foreach (string file in left)
        {
            two.Holding(file, file.EndsWith(SpeechModelFolder.PartExtension, StringComparison.Ordinal) ? 100 : null);
        }

        await using SpeechModelRun run = two.Start();
        TaskCompletionSource<string?> during = InUseWhileDownloading(run, two);
        await run.SettleAsync();

        Assert.True(run.InUse is "second", stopped);
        Assert.Equal([.. left.Where(file => file.StartsWith("first", StringComparison.Ordinal)).Order(StringComparer.Ordinal), "second-decoder.bin", "second-encoder.bin"], two.Files);
        Assert.Equal(asked, two.Asked);
        Assert.Equal(meanwhile, asked.Length is 0 ? null : await during.Task.WaitAsync(Eventually.Patience));
    }

    [Fact(DisplayName = "BR-CD-039: how much has come counts the files of the model already there")]
    public async Task HowMuchHasComeCountsTheFilesAlreadyThere()
    {
        await using SpeechModelHarness two = new("encoder", "decoder");
        two.Holding("first-encoder.bin");
        await using SpeechModelRun run = two.Start();
        long there = MadeUpSpeechModels.Content("first-encoder.bin").Length;
        TaskCompletionSource going = new(TaskCreationOptions.RunContinuationsAsynchronously);
        two.Server.Answer = async (asked, to, cancel) =>
        {
            await ModelServer.FirstBytesAsync(asked, to, 100, cancel);
            await going.Task.WaitAsync(cancel);
            await to.WriteAsync(MadeUpSpeechModels.Content(asked.Path.TrimStart('/')).AsMemory(100), cancel);
        };

        Task<bool> looking = run.LookAsync();
        await Eventually.Happens(() => run.Of("first").Received == there + 100, "the first bytes of the other file come");
        SpeechModelStanding during = run.Of("first");
        going.SetResult();
        await looking;

        Assert.Equal(SpeechModelState.Downloading, during.State);
        Assert.Equal(SpeechModelState.InUse, run.Of("first").State);
    }

    [Fact(DisplayName = "BR-CD-039: models asked for are downloaded one at a time in the order they were asked for, before the one chosen that is missing")]
    public async Task ModelsAskedForAreDownloadedInOrder()
    {
        await using SpeechModelRun run = harness.Start();
        int atOnce = 0;
        int most = 0;
        harness.Server.Answer = async (asked, to, cancel) =>
        {
            most = Math.Max(most, Interlocked.Increment(ref atOnce));
            await ModelServer.WholeAsync(asked, to, cancel);
            Interlocked.Decrement(ref atOnce);
        };

        run.Ask("third");
        run.Ask("second");
        await run.SettleAsync();

        Assert.Equal([Third, Second, First], harness.Asked);
        Assert.Equal(1, most);
        Assert.Equal([SpeechModelState.InUse, SpeechModelState.Ready, SpeechModelState.Ready], run.States);
    }

    [Fact(DisplayName = "BR-CD-039: choosing another model during a download is followed at once and lets the download go on to its end")]
    public async Task ChoosingAnotherLetsTheDownloadGoOn()
    {
        harness.Holding(Second);
        await using SpeechModelRun run = harness.Start();
        TaskCompletionSource going = HeldAfterTheFirstBytes();

        Task<bool> looking = run.LookAsync();
        await Eventually.Happens(() => run.Of("first").Received is 100, "the first bytes come");
        Assert.Equal("second meanwhile", run.InUse);
        await run.ChooseAsync("second");
        await Eventually.Happens(() => run.InUse is "second", "the choice is followed");
        Assert.Equal(new SpeechModelStanding(harness.Model("first"), SpeechModelState.Downloading, 100), run.Of("first"));
        going.SetResult();
        await looking;

        Assert.Equal([SpeechModelState.Ready, SpeechModelState.InUse, SpeechModelState.Missing], run.States);
        Assert.Equal([First], harness.Asked);
    }

    [Fact(DisplayName = "BR-CD-039: asking for the model being downloaded does not start it over")]
    public async Task AskingForTheModelBeingDownloadedDoesNotStartItOver()
    {
        await using SpeechModelRun run = harness.Start();
        TaskCompletionSource going = HeldAfterTheFirstBytes();

        Task<bool> looking = run.LookAsync();
        await Eventually.Happens(() => run.Of("first").Received is 100, "the first bytes come");
        int read = harness.Settings.Reads;
        Assert.Equal(new SpeechModelStanding(harness.Model("first"), SpeechModelState.Downloading, 100), run.Ask("first"));
        run.Tell();
        await Eventually.Happens(() => harness.Settings.Reads > read, "the call is heard");
        going.SetResult();
        await looking;
        await run.SettleAsync();

        Assert.Equal("first", run.InUse);
        Assert.Equal([First], harness.Asked);
    }

    [Fact(DisplayName = "BR-CD-039: a download called off is missing at once, is broken off, leaves no part, and the one that waited follows, while the model chosen is not downloaded by itself again")]
    public async Task ADownloadCalledOffIsBrokenOff()
    {
        await using SpeechModelRun run = harness.Start();
        harness.Server.Answer = StallAsync;

        Task<bool> looking = run.LookAsync();
        await Eventually.Happens(() => run.Of("first").Received is 100, "the first bytes come");
        run.Ask("second");
        Assert.Equal(new SpeechModelStanding(harness.Model("first"), SpeechModelState.Missing), run.CallOff("first"));
        Assert.Equal(SpeechModelState.Downloading, run.Of("second").State);

        Assert.True(await looking);
        Assert.Empty(harness.Files);

        harness.Server.Answer = ModelServer.WholeAsync;
        await run.SettleAsync();
        await AfterAsync(run, TimeSpan.FromDays(30), asked: 2);
        Assert.Equal([SpeechModelState.Missing, SpeechModelState.InUse, SpeechModelState.Missing], run.States);
        Assert.Equal([First, Second], harness.Asked);
        Assert.DoesNotContain(harness.Log.Lines, line => line.Level >= LogLevel.Warning);

        run.Ask("first");
        await run.SettleAsync();
        Assert.Equal("first", run.InUse);
    }

    [Fact(DisplayName = "BR-CD-039: the model chosen that was called off is downloaded by itself again once the app has started again")]
    public async Task AModelCalledOffIsDownloadedAgainAfterARestart()
    {
        await using (SpeechModelRun run = harness.Start())
        {
            run.Ask("first");
            run.CallOff("first");
            await run.SettleAsync();
            Assert.Empty(harness.Asked);
        }

        await using SpeechModelRun again = harness.Start();
        await again.SettleAsync();

        Assert.Equal("first", again.InUse);
    }

    [Fact(DisplayName = "BR-CD-039: a model that waits and is called off is never asked for, and the download before it goes on")]
    public async Task AModelThatWaitsAndIsCalledOffIsNeverAskedFor()
    {
        await using SpeechModelRun run = harness.Start();
        TaskCompletionSource going = HeldAfterTheFirstBytes();

        Task<bool> looking = run.LookAsync();
        await Eventually.Happens(() => run.Of("first").Received is 100, "the first bytes come");
        Assert.Equal(SpeechModelState.Waiting, run.Ask("second").State);
        Assert.Equal(SpeechModelState.Missing, run.CallOff("second").State);
        going.SetResult();
        await looking;
        await run.SettleAsync();

        Assert.Equal([First], harness.Asked);
        Assert.Equal("first", run.InUse);
    }

    [Fact(DisplayName = "BR-CD-039: a download called off and asked for again at once begins anew once the one before has stopped, and only one is under way at a time")]
    public async Task ADownloadAskedForAgainAtOnceBeginsAnew()
    {
        await using SpeechModelRun run = harness.Start();
        harness.Server.Answer = StallAsync;

        Task<bool> looking = run.LookAsync();
        await Eventually.Happens(() => run.Of("first").Received is 100, "the first bytes come");
        harness.Server.Answer = ModelServer.WholeAsync;
        run.CallOff("first");
        Assert.Equal(new SpeechModelStanding(harness.Model("first"), SpeechModelState.Downloading, 0), run.Ask("first"));

        Assert.True(await looking);
        Assert.Empty(harness.Files);
        await run.SettleAsync();

        Assert.Equal("first", run.InUse);
        Assert.Equal([First, First], harness.Asked);
    }

    [Theory(DisplayName = "BR-CD-039: a model deleted after the last of its file came and before its download has ended is missing at once, and asked for again right then it is downloaded once more")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AModelDeletedBeforeItsDownloadHasEndedIsDownloadedOnceMore(bool byHand)
    {
        harness.Holding(First);
        await using SpeechModelRun run = harness.Start();
        await run.SettleAsync();
        TaskCompletionSource going = HeldAfterTheFirstBytes();
        run.Ask("second");
        Task<bool> looking = run.LookAsync();
        await Eventually.Happens(() => run.Of("second").Received is 100, "the first bytes come");
        TaskCompletionSource ending = await HeldBeforeItEndsAsync(run);
        going.SetResult();
        await Eventually.Happens(() => run.Of("second").State is SpeechModelState.Ready, "the file is put in place");

        if (byHand)
        {
            File.Delete(Path.Combine(harness.Path, Second));
        }
        else
        {
            Assert.Null(run.Delete("second"));
        }

        Assert.Equal(new SpeechModelStanding(harness.Model("second"), SpeechModelState.Missing), run.Of("second"));
        Assert.Equal(new SpeechModelStanding(harness.Model("second"), SpeechModelState.Downloading, 0), run.Ask("second"));
        Assert.False(looking.IsCompleted);
        ending.SetResult();
        Assert.True(await looking);
        await run.SettleAsync();

        Assert.Equal([SpeechModelState.InUse, SpeechModelState.Ready, SpeechModelState.Missing], run.States);
        Assert.Equal([Second, Second], harness.Asked);
    }

    [Theory(DisplayName = "BR-CD-039: what was called off while its room was being measured does not begin and is not said to have failed, whether there is room or not")]
    [InlineData(long.MaxValue)]
    [InlineData(0L)]
    public async Task ADownloadCalledOffBeforeItBeginsDoesNotBegin(long free)
    {
        harness.Room.Free = free;
        await using SpeechModelRun run = harness.Start();
        harness.Room.OnAsking = () =>
        {
            harness.Room.OnAsking = null;
            run.CallOff("first");
        };

        await run.SettleAsync();

        Assert.Equal(SpeechModelState.Missing, run.Of("first").State);
        Assert.Empty(harness.Asked);
        Assert.Empty(harness.Log.Lines);
    }

    [Fact(DisplayName = "BR-CD-039: a choice made while the files are being checked is followed at the next look, and both models keep their files")]
    public async Task AModelChosenDuringTheCheckIsFollowed()
    {
        harness.Holding(First).Holding(Second);
        await harness.ChooseAsync("second");
        await using SpeechModelRun run = harness.Start();
        harness.Settings.AfterReading = async _ =>
        {
            harness.Settings.AfterReading = null;
            await run.ChooseAsync("first");
        };

        await run.LookAsync();
        await run.LookAsync();

        Assert.Equal("first", run.InUse);
        Assert.Equal([First, Second], harness.Files);
        Assert.Empty(harness.Asked);
    }

    [Fact(DisplayName = "BR-CD-039: every model offered is checked at each look, the ones not chosen included, and a wrong file of one is deleted without being downloaded")]
    public async Task EveryModelIsCheckedAtEachLook()
    {
        harness.Holding(First).Holding(Second).Holding(Third, firstBytes: 100);
        await using SpeechModelRun run = harness.Start();
        Assert.Equal([SpeechModelState.Checking, SpeechModelState.Checking, SpeechModelState.Missing], run.States);

        await run.SettleAsync();
        Assert.Equal([SpeechModelState.InUse, SpeechModelState.Ready, SpeechModelState.Missing], run.States);
        Assert.Equal([First, Second], harness.Files);

        harness.Holding(Third);
        Assert.Equal(SpeechModelState.Checking, run.Of("third").State);
        await run.SettleAsync();

        Assert.Equal(SpeechModelState.Ready, run.Of("third").State);
        Assert.Empty(harness.Asked);
    }

    [Fact(DisplayName = "BR-CD-039: the files of the model chosen are checked before those of the others, whatever its place in the list")]
    public async Task TheModelChosenIsCheckedFirst()
    {
        harness.Holding(First, firstBytes: 100).Holding(Second, firstBytes: 100).Holding(Third, firstBytes: 100);
        await harness.ChooseAsync("third");
        await using SpeechModelRun run = harness.Start();

        await run.LookAsync();

        string[] told = [.. harness.FolderLog.Lines.Select(line => line.Line)];
        Assert.Equal([Third, First, Second], told.Select(line => Assert.Single([First, Second, Third], file => line.Contains(file, StringComparison.Ordinal))));
    }

    [Fact(DisplayName = "BR-CD-039: a model asked for after the app has started again, before its file was checked, is not downloaded once more")]
    public async Task AModelAskedForBeforeItsFileWasCheckedIsNotDownloadedOnceMore()
    {
        harness.Holding(First).Holding(Second);
        await using SpeechModelRun run = harness.Start();

        Assert.Equal(SpeechModelState.Checking, run.Ask("second").State);
        await run.SettleAsync();

        Assert.Equal([SpeechModelState.InUse, SpeechModelState.Ready, SpeechModelState.Missing], run.States);
        Assert.Empty(harness.Asked);
    }

    [Theory(DisplayName = "BR-CD-039: while the file of the model chosen is wrong or gone another that is ready stands in for it, and the one chosen is downloaded by itself and takes its place")]
    [InlineData(100)]
    [InlineData(null)]
    public async Task AnotherStandsInWhileTheChosenOneIsWrongOrGone(int? firstBytes)
    {
        harness.Holding(Second);

        if (firstBytes is not null)
        {
            harness.Holding(First, firstBytes);
        }

        await using SpeechModelRun run = harness.Start();
        TaskCompletionSource<string?> meanwhile = InUseWhileDownloading(run);
        await run.SettleAsync();

        Assert.Equal(("second meanwhile", "first"), (await meanwhile.Task.WaitAsync(Eventually.Patience), run.InUse));
        Assert.Equal([First, Second], harness.Files);
        Assert.Equal([First], harness.Asked);
    }

    [Fact(DisplayName = "BR-CD-039: a file put in by hand during a download is checked at the next look, and the model chosen whose file was lost meanwhile waits and is downloaded next")]
    public async Task TheFilesAreLookedAtDuringADownload()
    {
        harness.Holding(First);
        await using SpeechModelRun run = harness.Start();
        await run.SettleAsync();
        TaskCompletionSource going = HeldAfterTheFirstBytes();
        run.Ask("second");
        Task<bool> looking = run.LookAsync();
        await Eventually.Happens(() => run.Of("second").Received is 100, "the first bytes come");

        File.Delete(Path.Combine(harness.Path, First));
        harness.Holding(Third);
        Assert.Equal([SpeechModelState.Missing, SpeechModelState.Downloading, SpeechModelState.Checking], run.States);
        await Eventually.Happens(() => harness.Clock.Pending >= 2, "the job waits for the next look beside the download");
        harness.Clock.Turn(TimeSpan.FromSeconds(59));
        Assert.Equal(SpeechModelState.Checking, run.Of("third").State);
        run.Tell();
        await Eventually.Happens(() => run.InUse is "third meanwhile", "the file put in by hand is checked");
        await Eventually.Happens(() => run.Of("first").State is SpeechModelState.Waiting, "the model chosen is in line");

        going.SetResult();
        await looking;
        await run.SettleAsync();

        Assert.Equal([Second, First], harness.Asked);
        Assert.Equal("first", run.InUse);
    }

    [Fact(DisplayName = "BR-CD-039: a look during a download leaves the file of the model being downloaded alone, and what was downloaded takes its place")]
    public async Task ALookDuringADownloadLeavesItsFileAlone()
    {
        await using SpeechModelRun run = harness.Start();
        TaskCompletionSource going = HeldAfterTheFirstBytes();
        Task<bool> looking = run.LookAsync();
        await Eventually.Happens(() => run.Of("first").Received is 100, "the first bytes come");

        harness.Holding(First, firstBytes: 50).Holding(Third);
        run.Tell();
        await Eventually.Happens(() => run.InUse is "third meanwhile", "the other files are checked");
        Assert.Equal(50, new FileInfo(Path.Combine(harness.Path, First)).Length);
        going.SetResult();
        await looking;

        Assert.Equal("first", run.InUse);
        Assert.Equal(MadeUpSpeechModels.Content(First), await File.ReadAllBytesAsync(Path.Combine(harness.Path, First)));
    }

    [Fact(DisplayName = "BR-CD-039: a look during a download that cannot read the settings does not break the download off")]
    public async Task ALookThatFailsDuringADownloadLeavesItAlone()
    {
        await using SpeechModelRun run = harness.Start();
        TaskCompletionSource going = HeldAfterTheFirstBytes();
        Task<bool> looking = run.LookAsync();
        await Eventually.Happens(() => run.Of("first").Received is 100, "the first bytes come");

        harness.Settings.AfterReading = _ => throw new InvalidOperationException("the database is away");
        run.Tell();
        await Eventually.Happens(() => harness.Log.Lines.Any(line => line.Level is LogLevel.Error), "the look fails");
        harness.Settings.AfterReading = null;
        going.SetResult();
        await looking;

        Assert.Equal("first", run.InUse);
        Assert.Equal([First], harness.Asked);
    }

    [Fact(DisplayName = "BR-CD-039: stopping the app during a download leaves no part, and after it has started again only the model chosen is downloaded by itself")]
    public async Task StoppingTheAppDuringADownloadLeavesNoPart()
    {
        harness.Holding(First);

        await using (SpeechModelRun run = harness.Start())
        {
            await run.SettleAsync();
            run.Ask("second");
            run.Ask("third");
            await StopPartWayAsync(run);
            Assert.Equal([First], harness.Files);
        }

        harness.Server.Answer = ModelServer.WholeAsync;
        await using SpeechModelRun again = harness.Start();
        await again.SettleAsync();

        Assert.Equal([SpeechModelState.InUse, SpeechModelState.Missing, SpeechModelState.Missing], again.States);
        Assert.Equal([Second], harness.Asked);
    }

    [Fact(DisplayName = "BR-CD-039: a call that comes during a look is not lost: the running job looks again without waiting")]
    public async Task ACallDuringALookIsNotLost()
    {
        harness.Holding(First).Holding(Second);
        await using SpeechModelRun run = harness.Start();
        int looks = 0;
        harness.Settings.AfterReading = async _ =>
        {
            if (Interlocked.Increment(ref looks) is 1)
            {
                await run.ChooseAsync("second");
            }
        };

        await run.Job.StartAsync(CancellationToken.None);
        await Eventually.Happens(() => harness.Clock.Pending is 1, "the job waits for its first look");
        harness.Clock.Turn(SpeechModelDownloadSettings.Default.BeforeFirstLook);
        await Eventually.Happens(() => run.InUse is "second", "the job follows the choice made during its look");
        await run.Job.StopAsync(CancellationToken.None);
    }

    [Fact(DisplayName = "BR-CD-039: the running job waits a while after the app has started, looks as soon as it is told, and stops part way through a download without leaving a part")]
    public async Task TheRunningJobWaitsLooksWhenToldAndStops()
    {
        await using SpeechModelRun run = harness.Start();

        await run.Job.StartAsync(CancellationToken.None);
        await Eventually.Happens(() => harness.Clock.Waiting is [{ TotalMinutes: 1 }], "the job waits for its first look");
        Assert.Equal(0, harness.Settings.Reads);

        run.Tell();
        await Eventually.Happens(() => run.InUse is "first", "the job looks when told");

        harness.Server.Answer = StallAsync;
        run.Ask("second");
        await Eventually.Happens(() => run.Of("second").Received is 100, "the other is being downloaded");
        await run.Job.StopAsync(CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Equal([First], harness.Files);
        Assert.DoesNotContain(harness.Log.Lines, line => line.Level >= LogLevel.Warning);
    }

    [Fact(DisplayName = "BR-CD-039: a disk with too little room is not begun on: what lacks is told, and it is tried again an hour later, or as soon as the model is asked for")]
    public async Task ADiskWithTooLittleRoomIsNotBegunOn()
    {
        harness.Room.Free = Size + Spare - 1;
        await using SpeechModelRun run = harness.Start();

        await run.LookAsync();
        Assert.Equal((SpeechModelState.Failed, new SpeechModelSetback(SpeechModelFailure.NoSpace, 1)), (run.Of("first").State, run.Of("first").Setback));
        Assert.Empty(harness.Asked);

        harness.Room.Free = long.MaxValue;
        harness.Clock.Turn(TimeSpan.FromMinutes(59));
        await run.LookAsync();
        Assert.Empty(harness.Asked);

        run.Ask("first");
        await run.LookAsync();
        Assert.Equal("first", run.InUse);
    }

    [Fact(DisplayName = "BR-CD-039: exactly the room of what is left and 256 MB is enough, and room that cannot be measured is tried")]
    public async Task ExactlyEnoughRoomIsEnough()
    {
        await using SpeechModelHarness two = new("encoder", "decoder");
        two.Holding("first-encoder.bin");
        two.Room.Free = MadeUpSpeechModels.Content("first-decoder.bin").Length + Spare;
        await using SpeechModelRun run = two.Start();
        harness.Room.Free = null;
        await using SpeechModelRun unmeasured = harness.Start();

        await run.LookAsync();
        await unmeasured.LookAsync();

        Assert.Equal(("first", "first"), (run.InUse, unmeasured.InUse));
    }

    [Theory(DisplayName = "BR-CD-039: a disk that fills part way is told with what lacks of the rest, also when the room cannot be measured, and leaves no part")]
    [InlineData(1000L, 1000)]
    [InlineData(null, 0)]
    public async Task ADiskThatFillsPartWayIsTold(long? free, long counted)
    {
        await using SpeechModelRun run = harness.Start();
        harness.Room.Free = null;
        harness.Room.OnAsking = () =>
        {
            harness.Room.OnAsking = null;
            harness.Room.Free = free;
            File.CreateSymbolicLink(Path.Combine(harness.Path, First + SpeechModelFolder.PartExtension), "/dev/full");
        };

        await run.LookAsync();

        Assert.Empty(harness.Files);
        Assert.Equal(new SpeechModelSetback(SpeechModelFailure.NoSpace, Size + Spare - counted), run.Of("first").Setback);
    }

    [Fact(DisplayName = "BR-CD-039: a folder that cannot be written is told, nothing is asked for, and an hour later it is tried again")]
    public async Task AFolderThatCannotBeWrittenIsTold()
    {
        harness.Holding("in the way", firstBytes: 1);
        harness.Folder = "models/in the way";
        await using SpeechModelRun run = harness.Start();

        await run.LookAsync();
        Assert.Equal(new SpeechModelSetback(SpeechModelFailure.NotWritable), run.Of("first").Setback);
        Assert.Empty(harness.Asked);

        File.Delete(harness.Path);
        harness.Clock.Turn(TimeSpan.FromMinutes(59));
        await run.LookAsync();
        Assert.Null(run.InUse);

        harness.Clock.Turn(TimeSpan.FromMinutes(1));
        await run.LookAsync();
        Assert.Equal("first", run.InUse);
    }

    [Fact(DisplayName = "BR-CD-039: a folder standing in the place of the file is told before anything is asked for, and once it is gone the model is downloaded at the next try")]
    public async Task AFolderInThePlaceOfTheFileIsTold()
    {
        harness.Holding($"{First}/in the way");
        await using SpeechModelRun run = harness.Start();

        await run.LookAsync();
        Assert.Equal(new SpeechModelSetback(SpeechModelFailure.NotWritable), run.Of("first").Setback);
        await AfterAsync(run, TimeSpan.FromHours(1), asked: 0);
        Assert.Single(harness.Log.Lines, line => line.Level is LogLevel.Warning);

        Directory.Delete(Path.Combine(harness.Path, First), recursive: true);
        await AfterAsync(run, TimeSpan.FromHours(1), asked: 1);
        Assert.Equal("first", run.InUse);
    }

    [Fact(DisplayName = "BR-CD-039: a model asked for is downloaded at the next look, also when the look that was told could not read the settings")]
    public async Task ACallIsNotLostWhenTheSettingsCannotBeRead()
    {
        await using SpeechModelRun run = harness.Start();
        harness.Server.Answer = Unreachable;
        await run.LookAsync();
        harness.Server.Answer = ModelServer.WholeAsync;

        run.Ask("first");
        harness.Settings.AfterReading = _ => throw new InvalidOperationException("the database is away");
        await Assert.ThrowsAsync<InvalidOperationException>(run.LookAsync);
        harness.Settings.AfterReading = null;
        await run.LookAsync();

        Assert.Equal("first", run.InUse);
    }

    [Fact(DisplayName = "BR-CD-039: a host that cannot be reached is tried again an hour later, and a damaged file a day later, while the other model stays in use, each told once however often it fails")]
    public async Task AFailedDownloadIsTriedAgainLater()
    {
        harness.Holding(First);
        await harness.ChooseAsync("second");
        await using SpeechModelRun run = harness.Start();
        harness.Server.Answer = Unreachable;

        await run.LookAsync();
        Assert.Equal(new SpeechModelSetback(SpeechModelFailure.Unreachable), run.Of("second").Setback);
        Assert.Equal("first meanwhile", run.InUse);

        await AfterAsync(run, TimeSpan.FromMinutes(59), asked: 1);
        await AfterAsync(run, TimeSpan.FromMinutes(1), asked: 2);

        harness.Server.Answer = async (_, to, cancel) =>
        {
            await ModelServer.HeadAsync(to, 200, cancel, "Content-Length: 3");
            await to.WriteAsync("odd"u8.ToArray(), cancel);
        };
        await AfterAsync(run, TimeSpan.FromHours(1), asked: 3);
        Assert.Equal(new SpeechModelSetback(SpeechModelFailure.Damaged), run.Of("second").Setback);

        harness.Server.Answer = ModelServer.WholeAsync;
        await AfterAsync(run, TimeSpan.FromHours(23), asked: 3);
        Assert.Equal("first meanwhile", run.InUse);
        await AfterAsync(run, TimeSpan.FromHours(1), asked: 4);

        Assert.Equal("second", run.InUse);
        Assert.Equal([First, Second], harness.Files);
        Assert.Equal(2, harness.Log.Lines.Count(line => line.Level is LogLevel.Warning));
    }

    [Fact(DisplayName = "BR-CD-039: a model that was only asked for and failed is not tried again by itself, whatever it failed of, and is as soon as it is asked for again")]
    public async Task AModelOnlyAskedForIsNotTriedAgainByItself()
    {
        harness.Holding(First);
        await using SpeechModelRun run = harness.Start();
        harness.Server.Answer = Unreachable;
        run.Ask("second");
        await run.SettleAsync();
        Assert.Equal(new SpeechModelSetback(SpeechModelFailure.Unreachable), run.Of("second").Setback);

        harness.Server.Answer = ModelServer.WholeAsync;
        await AfterAsync(run, TimeSpan.FromDays(30), asked: 1);
        Assert.Equal((SpeechModelState.Failed, "first"), (run.Of("second").State, run.InUse));

        run.Ask("second");
        await run.SettleAsync();
        Assert.Equal(SpeechModelState.Ready, run.Of("second").State);
    }

    [Fact(DisplayName = "BR-CD-039: a failed download does not hold up the next in line")]
    public async Task AFailedDownloadDoesNotHoldUpTheNext()
    {
        await using SpeechModelRun run = harness.Start();
        harness.Server.Answer = (asked, to, cancel) => asked.Path == $"/{Second}" ? Unreachable(asked, to, cancel) : ModelServer.WholeAsync(asked, to, cancel);
        run.Ask("second");
        run.Ask("third");

        await run.SettleAsync();

        Assert.Equal([SpeechModelState.InUse, SpeechModelState.Failed, SpeechModelState.Ready], run.States);
        Assert.Equal([Second, Third, First], harness.Asked);
    }

    [Fact(DisplayName = "BR-CD-039: a file put in by hand after a failed download ends the wait, and once it is taken away again the model is asked for at the next look")]
    public async Task AFilePutInByHandEndsTheWait()
    {
        await using SpeechModelRun run = harness.Start();
        harness.Server.Answer = Unreachable;
        await run.LookAsync();
        harness.Server.Answer = ModelServer.WholeAsync;

        harness.Holding(First);
        await run.LookAsync();
        Assert.Equal(("first", 1), (run.InUse, harness.Asked.Length));

        File.Delete(Path.Combine(harness.Path, First));
        await run.LookAsync();

        Assert.Equal(("first", 2), (run.InUse, harness.Asked.Length));
    }

    [Fact(DisplayName = "BR-CD-039: files the list does not name are never deleted, parts of them included")]
    public async Task FilesTheListDoesNotNameAreNeverDeleted()
    {
        harness.Holding(First).Holding("a model of a later version.bin").Holding("a model of a later version.bin.part").Holding("second-model.bin.part", 100);
        await harness.ChooseAsync("second");
        await using SpeechModelRun run = harness.Start();

        await run.LookAsync();

        Assert.Equal(["a model of a later version.bin", "a model of a later version.bin.part", First, Second], harness.Files);
    }

    [Fact(DisplayName = "BR-CD-039: with no model this machine can run the job ends at once and touches nothing")]
    public async Task WithNoModelTheJobEnds()
    {
        await using SpeechModelHarness none = new() { Models = new SpeechModels([MadeUpSpeechModels.Of("first", runsHere: false)]) };
        await using SpeechModelRun run = none.Start();

        await run.Job.StartAsync(CancellationToken.None);
        await run.Job.ExecuteTask!.WaitAsync(Eventually.Patience);

        Assert.Equal((0, false), (none.Settings.Reads, Directory.Exists(none.Path)));
    }

    [Fact(DisplayName = "BR-CD-039: a look that fails is told, and the running job goes on to the next")]
    public async Task ALookThatFailsDoesNotEndTheJob()
    {
        await using SpeechModelRun run = harness.Start();
        harness.Settings.AfterReading = _ => throw new InvalidOperationException("the database is away");

        await run.Job.StartAsync(CancellationToken.None);
        run.Tell();
        await Eventually.Happens(() => harness.Log.Lines.Any(line => line.Level is LogLevel.Error), "the look fails");
        harness.Settings.AfterReading = null;
        await Eventually.Happens(() => harness.Clock.Waiting is [{ TotalMinutes: 1 }], "the job waits for its next look");
        harness.Clock.Turn(TimeSpan.FromMinutes(1));

        await Eventually.Happens(() => run.InUse is "first", "the next look passes");
        await run.Job.StopAsync(CancellationToken.None);
    }

    private static Task Unreachable(AskedOfTheServer asked, Stream to, CancellationToken cancellationToken)
        => ModelServer.HeadAsync(to, 503, cancellationToken, "Content-Length: 0");

    private static async Task StallAsync(AskedOfTheServer asked, Stream to, CancellationToken cancellationToken)
    {
        await ModelServer.FirstBytesAsync(asked, to, 100, cancellationToken);

        while (true)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(5), cancellationToken);
        }
    }

    private TaskCompletionSource HeldAfterTheFirstBytes()
    {
        TaskCompletionSource going = new(TaskCreationOptions.RunContinuationsAsynchronously);

        harness.Server.Answer = async (asked, to, cancel) =>
        {
            await ModelServer.FirstBytesAsync(asked, to, 100, cancel);
            await going.Task.WaitAsync(cancel);
            await to.WriteAsync(MadeUpSpeechModels.Content(asked.Path.TrimStart('/')).AsMemory(100), cancel);
        };

        return going;
    }

    private async Task<TaskCompletionSource> HeldBeforeItEndsAsync(SpeechModelRun run)
    {
        TaskCompletionSource beside = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource ending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Settings.AfterReading = async _ =>
        {
            harness.Settings.AfterReading = null;
            beside.SetResult();
            await ending.Task;
        };
        run.Tell();
        await beside.Task.WaitAsync(Eventually.Patience);

        return ending;
    }

    private async Task StopPartWayAsync(SpeechModelRun run)
    {
        using CancellationTokenSource stopping = new();
        harness.Server.Answer = StallAsync;

        Task<bool> looking = run.Job.LookAsync(stopping.Token);
        await Eventually.Happens(() => run.Board.Read().Any(standing => standing.Received is 100), "the first bytes come");
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => looking);
    }

    private async Task AfterAsync(SpeechModelRun run, TimeSpan waited, int asked)
    {
        harness.Clock.Turn(waited);
        await run.LookAsync();

        Assert.Equal(asked, harness.Asked.Length);
    }

    private TaskCompletionSource<string?> InUseWhileDownloading(SpeechModelRun run, SpeechModelHarness? of = null)
    {
        TaskCompletionSource<string?> seen = new(TaskCreationOptions.RunContinuationsAsynchronously);

        (of ?? harness).Server.Answer = async (asked, to, cancel) =>
        {
            seen.TrySetResult(run.InUse);
            await ModelServer.WholeAsync(asked, to, cancel);
        };

        return seen;
    }
}
