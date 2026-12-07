using Carina.Domain.Channels;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using static Carina.Infrastructure.Tests.Unit.Infra.Segments.LearningFollowHarness;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class FfmpegLearningFollowerTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly TempTree room = new();

    private readonly HeldLearningExtractions extractions = new();

    private readonly HeardOf<FfmpegLearningFollower> heard = new();

    private readonly ServiceProvider provider;

    private readonly Recording recording = Made(Mounted, 7501, Now);

    public FfmpegLearningFollowerTests()
    {
        provider = new ServiceCollection()
            .AddSingleton<ILearningExtractionRepository>(extractions)
            .AddSingleton<ILearningDataRepository>(new HeldLearningData())
            .BuildServiceProvider();
    }

    public void Dispose()
    {
        provider.Dispose();
        room.Dispose();
    }

    [Fact(DisplayName = "a recording whose file cannot be opened is settled as taken partway, and the warning carries what opening it threw")]
    public async Task AFileThatCannotBeOpenedIsWarnedAboutWithWhatWasThrown()
    {
        await FollowAsync();

        WrittenLine line = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains("its file could no longer be read", line.Text, StringComparison.Ordinal);
        Assert.IsType<FileNotFoundException>(line.Thrown);
        Assert.Equal(recording.Id.Wire, line.Value("Recording"));
        Assert.Equal(LearningExtractionState.Partial, extractions.Row(recording.Id)?.State);
    }

    [Fact(DisplayName = "a follow that throws is one error with the recording and what was thrown, saying its record is written as failed, and no second line")]
    public async Task AFollowThatThrowsIsOneError()
    {
        int saves = 0;
        extractions.FailsSaving = _ => saves++ is 0;

        await FollowAsync();

        WrittenLine line = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.IsType<InvalidOperationException>(line.Thrown);
        Assert.Equal(recording.Id.Wire, line.Value("Recording"));
        Assert.Equal("is written as failed", line.Value("Record"));
        Assert.Equal(LearningExtractionState.Failed, extractions.Row(recording.Id)?.State);
    }

    [Fact(DisplayName = "a follow that throws and whose record cannot be written either still says so in its one error, and what the writing threw rises")]
    public async Task AFollowWhoseRecordCannotBeWrittenStillSaysSo()
    {
        extractions.FailsSaving = _ => true;

        await Assert.ThrowsAsync<InvalidOperationException>(FollowAsync);

        WrittenLine line = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.IsType<InvalidOperationException>(line.Thrown);
        Assert.Equal("could not be written as failed", line.Value("Record"));
    }

    private async Task FollowAsync()
    {
        FollowedRecording followed = new(
            recording.Id,
            Path.Combine(room.Root, "gone.m2ts"),
            new ServiceId(1),
            ExtractionVersion.Current);
        FfmpegLearningFollower follower = new(
            new MachineSettings(),
            new LearningFollowSettings(),
            new LearningRecords(provider.GetRequiredService<IServiceScopeFactory>()),
            TimeProvider.System,
            heard);

        await extractions.AddAsync(
            LearningExtraction.Following(recording.Id, ProgrammeCopy.Of(recording, null), ExtractionVersion.Current, Now),
            Cancel);
        followed.Ended();

        await follower.FollowAsync(followed, Cancel);
    }
}
