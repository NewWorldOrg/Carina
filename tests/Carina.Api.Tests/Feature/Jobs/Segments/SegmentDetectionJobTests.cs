using Carina.Api.Tests.Feature.Segments;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Api.Tests.Feature.Jobs.Segments;

[Trait("Category", "Feature")]
public sealed class SegmentDetectionJobTests
{
    [Fact(DisplayName = "BR-CS-002, BR-CD-029: once the day's round put what it learned in use, detection in spare time looks for the recordings still waiting to be detected with it")]
    public async Task OnceTheDaysRoundPutAVersionInUseDetectionLooksForTheRecordingsWaitingForIt()
    {
        await using SegmentTrainingFeature feature = new();
        feature.Trainer.Questions = WeeklyEpisodes.Asking(SegmentKind.Opening, 4, "架空の物語", "べつの航海", "さらに別の庭");
        SegmentDetectionJob detection = feature.Built.Services.GetRequiredService<SegmentDetectionJob>();
        await detection.LookAsync(CancellationToken.None);

        SegmentTrainingLook look = await feature.RoundAsync();
        await detection.LookAsync(CancellationToken.None);

        Assert.Equal(SegmentTrainingOutcome.Adopted, look.Round?.Outcome);
        Assert.Equal([1, 2], feature.Worklist.Asked);
    }
}
