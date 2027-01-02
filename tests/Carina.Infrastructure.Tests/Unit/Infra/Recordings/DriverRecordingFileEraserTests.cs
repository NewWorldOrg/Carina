using Carina.Domain.Captions;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Thumbnails;
using Carina.Infrastructure.Integrity;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class DriverRecordingFileEraserTests
{
    private static readonly OutputRoot Bulk = new("bulk");

    private readonly ErasingDriverClient driver = new();

    [Fact(DisplayName = "throwing a recording away does not wait for a disk that does not answer: it is refused as out of reach, and the driver is not asked to take the file away")]
    public async Task ThrowingAwayDoesNotWaitForADiskThatDoesNotAnswer()
    {
        RecordingId id = RecordingId.New();
        using var disk = new TempTree();
        disk.Holding(RecordingMove.FileOf(id), 100);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, disk.Root));
        using DiskThatDoesNotAnswer silent = await DiskThatDoesNotAnswer.OfAsync(Bulk);
        DriverRecordingFileEraser eraser = new(
            driver,
            new LocalRecordingFileSurvey(mounts, silent.Reads, NullLogger<LocalRecordingFileSurvey>.Instance),
            new ThumbnailSettings(),
            new CaptionSettings(),
            NullLogger<DriverRecordingFileEraser>.Instance);

        RecordingErasure refused = await eraser.EraseAsync(id, Bulk, CancellationToken.None);

        Assert.Equal(ErasureFault.RootOutOfReach, refused.Fault);
        Assert.Empty(driver.Asked);
    }
}
