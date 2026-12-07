using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class LowestPriorityCheckTests
{
    [Fact(DisplayName = "a thread that could not be lowered is warned about once, naming the nice value it was to run at and why it was refused")]
    public void AThreadThatCouldNotBeLoweredIsWarnedAbout()
    {
        using LowestPriorityScheduler scheduler = new();
        HeardOf<LowestPriorityCheck> heard = new();
        using LowestPriorityCheck check = new(scheduler, heard);

        check.Tell(ThreadLowering.Refused("setpriority was refused with errno 13 (Permission denied)"));

        HeardLine warned = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Warning, warned.Level);
        Assert.Equal(LowestPriorityScheduler.LowestNice, warned.Value("Nice"));
        Assert.Equal("setpriority was refused with errno 13 (Permission denied)", warned.Value("Reason"));
        Assert.Contains("runs at the ordinary priority: setpriority was refused with errno 13", warned.Text, StringComparison.Ordinal);
        Assert.Null(warned.Thrown);
    }

    [Fact(DisplayName = "a thread that could not be lowered because the call itself could not be made is warned about with what was thrown")]
    public void AThreadWhoseCallCouldNotBeMadeIsWarnedAboutWithWhatWasThrown()
    {
        using LowestPriorityScheduler scheduler = new();
        HeardOf<LowestPriorityCheck> heard = new();
        using LowestPriorityCheck check = new(scheduler, heard);
        EntryPointNotFoundException missing = new("setpriority");

        check.Tell(ThreadLowering.Refused("setpriority could not be called in libc", missing));

        HeardLine warned = Assert.Single(heard.Lines);
        Assert.Equal(LogLevel.Warning, warned.Level);
        Assert.Same(missing, warned.Thrown);
        Assert.Equal("setpriority could not be called in libc", warned.Value("Reason"));
    }

    [Fact(DisplayName = "a thread that was lowered says so only at debug")]
    public void AThreadThatWasLoweredSaysSoOnlyAtDebug()
    {
        using LowestPriorityScheduler scheduler = new();
        HeardOf<LowestPriorityCheck> heard = new();
        using LowestPriorityCheck check = new(scheduler, heard);

        check.Tell(ThreadLowering.To(LowestPriorityScheduler.LowestNice));

        Assert.Equal(LogLevel.Debug, Assert.Single(heard.Lines).Level);
    }

    [Fact(DisplayName = "at start the check tells what the scheduler's own thread came to, once")]
    public async Task AtStartTheCheckTellsWhatTheSchedulersThreadCameTo()
    {
        using LowestPriorityScheduler scheduler = new();
        HeardOf<LowestPriorityCheck> heard = new();
        using LowestPriorityCheck check = new(scheduler, heard);
        ThreadLowering lowered = await scheduler.Lowered;

        await check.StartAsync(CancellationToken.None);
        await check.ExecuteTask!;
        await check.StopAsync(CancellationToken.None);

        HeardLine told = Assert.Single(heard.Lines);
        Assert.Equal(lowered.Nice is null ? LogLevel.Warning : LogLevel.Debug, told.Level);
        Assert.True(lowered.Nice is not null || lowered.Reason.Length > 0, "a thread that was not lowered carries no reason");
    }
}
