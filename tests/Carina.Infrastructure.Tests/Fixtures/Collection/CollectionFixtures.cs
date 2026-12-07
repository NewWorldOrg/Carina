using Carina.Domain.Base;
using Carina.Domain.Programmes;
using Carina.Infrastructure.Collection;
using Carina.Infrastructure.Tests.Fixtures.Clocks;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.Fixtures.Collection;

internal static class CollectionFixtures
{
    public static void WriterOnAStillClock(IServiceCollection replace)
        => replace.AddScoped(scope => new ProgrammeWriter(
            scope.GetRequiredService<IProgrammeRepository>(),
            new UnguardedWrites(),
            new StillClock(),
            new SilentEvents(),
            new CountedNotices()));

    public static void WriterThatNeverEnds(IServiceCollection replace)
        => replace.AddScoped(scope => new ProgrammeWriter(
            scope.GetRequiredService<IProgrammeRepository>(),
            new WritesThatNeverEnd(),
            new StillClock(),
            new SilentEvents(),
            new CountedNotices()));

    private sealed class WritesThatNeverEnd : IAtomicWrite
    {
        public async Task<T> AllOrNothingAsync<T>(
            Func<CancellationToken, Task<T>> write,
            CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

            throw new InvalidOperationException("The wait was meant to be called off.");
        }
    }
}
