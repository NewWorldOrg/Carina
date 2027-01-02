using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Integrity;
using Carina.Infrastructure.Recordings;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class PlacesOfThisProcessTests
{
    private static readonly ReservedDiskNames Names = PlacesOfThisProcess.Names(
        new IntegritySettings { OutputRoots = [new StorageRootPath(new OutputRoot("bulk"), "/made-up/bulk")] },
        RecordingSettings.Default,
        new EncodeSettings { OutputRoots = [new StorageRootPath(new OutputRoot("encoded"), "/made-up/encoded")] });

    [Fact(DisplayName = "every name the ledger sweep looks a place up by is one a found disk may not carry: the roots recorded to, the roots artefacts go into, the place of pictures and the place of captions")]
    public void EveryNameAPlaceIsLookedUpByIsHeld()
        => Assert.All(
            [
                new OutputRoot("bulk"),
                RecordingSettings.Default.OutputRoot,
                new OutputRoot("encoded"),
                LocalWrittenFileSurvey.ThumbnailPlace,
                LocalWrittenFileSurvey.CaptionPlace,
            ],
            name => Assert.True(Names.Holds(name)));

    [Fact(DisplayName = "a row under a root recorded to is that root's own, and a row under the name of any other place is set aside")]
    public void OnlyTheRootsRecordedToKeepTheirRows()
    {
        Assert.False(Names.SetsAside(new OutputRoot("bulk")));
        Assert.False(Names.SetsAside(RecordingSettings.Default.OutputRoot));
        Assert.All(
            [new OutputRoot("encoded"), LocalWrittenFileSurvey.ThumbnailPlace, LocalWrittenFileSurvey.CaptionPlace],
            name => Assert.True(Names.SetsAside(name)));
    }

    [Fact]
    public void TheSettingsAreAskedForSomethingRatherThanNothing()
    {
        Assert.Throws<ArgumentNullException>(() => PlacesOfThisProcess.Names(null!, RecordingSettings.Default, new EncodeSettings()));
        Assert.Throws<ArgumentNullException>(() => PlacesOfThisProcess.Names(new IntegritySettings(), null!, new EncodeSettings()));
        Assert.Throws<ArgumentNullException>(() => PlacesOfThisProcess.Names(new IntegritySettings(), RecordingSettings.Default, null!));
    }
}
