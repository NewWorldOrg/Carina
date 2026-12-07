using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class LowestPriorityCheckTests
{
    [Fact(DisplayName = "a thread that could not be lowered is warned about once, naming the nice value it was to run at")]
    public void AThreadThatCouldNotBeLoweredIsWarnedAbout()
    {
        using var scheduler = new LowestPriorityScheduler();
        var heard = new HeardOf<LowestPriorityCheck>();
        using var check = new LowestPriorityCheck(scheduler, heard);

        check.Tell(null);

        WrittenLine warned = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Warning, warned.Level);
        Assert.Equal(LowestPriorityScheduler.LowestNice, warned.Value("Nice"));
        Assert.Contains("runs at the ordinary priority", warned.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a thread that was lowered says so only at debug")]
    public void AThreadThatWasLoweredSaysSoOnlyAtDebug()
    {
        using var scheduler = new LowestPriorityScheduler();
        var heard = new HeardOf<LowestPriorityCheck>();
        using var check = new LowestPriorityCheck(scheduler, heard);

        check.Tell(LowestPriorityScheduler.LowestNice);

        Assert.Equal(LogLevel.Debug, Assert.Single(heard.Lines).Level);
    }

    [Fact(DisplayName = "at start the check tells what the scheduler's own thread came to, once")]
    public async Task AtStartTheCheckTellsWhatTheSchedulersThreadCameTo()
    {
        using var scheduler = new LowestPriorityScheduler();
        var heard = new HeardOf<LowestPriorityCheck>();
        using var check = new LowestPriorityCheck(scheduler, heard);
        int? lowered = await scheduler.Lowered;

        await check.StartAsync(CancellationToken.None);
        await check.ExecuteTask!;
        await check.StopAsync(CancellationToken.None);

        WrittenLine told = Assert.Single(heard.Lines);
        Assert.Equal(lowered is null ? LogLevel.Warning : LogLevel.Debug, told.Level);
    }
}
