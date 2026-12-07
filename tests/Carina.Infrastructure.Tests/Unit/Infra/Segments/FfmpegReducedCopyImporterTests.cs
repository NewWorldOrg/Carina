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
public sealed class FfmpegReducedCopyImporterTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly TempTree room = new();

    private readonly HeldLearningExtractions extractions = new();

    private readonly HeardOf<FfmpegReducedCopyImporter> heard = new();

    private readonly ServiceProvider provider;

    private readonly Recording recording = Made(Mounted, 7502, Now);

    public FfmpegReducedCopyImporterTests()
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

    [Fact(DisplayName = "a copy that cannot be imported for want of the programme is one warning with the recording and the kind of failure")]
    public async Task ACopyThatCannotBeImportedIsOneWarning()
    {
        await ImportAsync();

        WrittenLine line = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(recording.Id.Wire, line.Value("Recording"));
        Assert.Equal(ExtractionFailure.FfmpegMissing, line.Value("Failure"));
        Assert.Equal(LearningExtractionState.Failed, extractions.Row(recording.Id)?.State);
    }

    [Fact(DisplayName = "an import that throws is one error with the recording and what was thrown, saying its record is written as failed, and no second line")]
    public async Task AnImportThatThrowsIsOneError()
    {
        int saves = 0;
        extractions.FailsSaving = _ => saves++ is 0;

        await ImportAsync();

        WrittenLine line = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.IsType<InvalidOperationException>(line.Thrown);
        Assert.Equal(recording.Id.Wire, line.Value("Recording"));
        Assert.Equal("is written as failed", line.Value("Record"));
        Assert.Equal(LearningExtractionState.Failed, extractions.Row(recording.Id)?.State);
    }

    [Fact(DisplayName = "an import that throws and whose record cannot be written either still says so in its one error, and what the writing threw rises")]
    public async Task AnImportWhoseRecordCannotBeWrittenStillSaysSo()
    {
        extractions.FailsSaving = _ => true;

        await Assert.ThrowsAsync<InvalidOperationException>(ImportAsync);

        WrittenLine line = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Equal("could not be written as failed", line.Value("Record"));
    }

    private async Task ImportAsync()
    {
        ProgrammeCopy programme = ProgrammeCopy.Of(recording, null);
        LearningExtraction record = LearningExtraction.Waiting(recording.Id, programme, Now);
        FfmpegReducedCopyImporter importer = new(
            new MachineSettings { Programme = Path.Combine(room.Root, "no-such-programme") },
            new LearningRecords(provider.GetRequiredService<IServiceScopeFactory>()),
            TimeProvider.System,
            heard);

        record.Import(ExtractionVersion.CurrentFromReducedCopy, Now);
        await extractions.AddAsync(record, Cancel);

        await importer.ImportAsync(new ReducedCopy(room.Root, recording.Id, programme, TimeSpan.Zero, null), Cancel);
    }
}
