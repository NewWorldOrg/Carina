using Carina.Domain.Base;
using Carina.Domain.Logs;
using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Base;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class AtomicWriteTests(RepositoryDatabase database) : IAsyncLifetime
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime At = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private readonly ServiceProvider container = database.Infrastructure();

    private readonly string category = $"Made.Up.{Guid.NewGuid():N}";

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact]
    public async Task AWriteThatFailsPartWayLeavesNothingBehindAndWhatItThrewIsWhatComesOut()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        IAtomicWrite atomic = scope.ServiceProvider.GetRequiredService<IAtomicWrite>();
        InvalidOperationException mistake = new("a made-up mistake after the first row was written");

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => atomic.AllOrNothingAsync<int>(
                async cancellationToken =>
                {
                    await WriteAsync(context, cancellationToken);

                    throw mistake;
                },
                Cancel));

        Assert.Same(mistake, thrown);
        Assert.Null(context.Database.CurrentTransaction);
        Assert.Equal(0, await KeptAsync());
    }

    [Fact]
    public async Task AWriteTheDatabaseRefusedIsUndoneWholeAndTheRefusalIsWhatComesOut()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        IAtomicWrite atomic = scope.ServiceProvider.GetRequiredService<IAtomicWrite>();

        await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => atomic.AllOrNothingAsync(
                async cancellationToken =>
                {
                    await WriteAsync(context, cancellationToken);

                    return await context.Database.ExecuteSqlRawAsync("SELECT 1 / 0", cancellationToken);
                },
                Cancel));

        Assert.Null(context.Database.CurrentTransaction);
        Assert.Equal(0, await KeptAsync());
    }

    [Fact]
    public async Task TheSameConnectionWritesAgainAfterAWriteThatFailed()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        IAtomicWrite atomic = scope.ServiceProvider.GetRequiredService<IAtomicWrite>();

        await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => atomic.AllOrNothingAsync(
                cancellationToken => context.Database.ExecuteSqlRawAsync("SELECT 1 / 0", cancellationToken),
                Cancel));
        await atomic.AllOrNothingAsync(cancellationToken => WriteAsync(context, cancellationToken), Cancel);

        Assert.Equal(1, await KeptAsync());
    }

    private async Task<int> WriteAsync(CarinaDbContext context, CancellationToken cancellationToken)
    {
        context.Add(LogLine.Write(At, LogSource.Api, LogLevel.Information, category, "A made-up line.", null, []));

        return await context.SaveChangesAsync(cancellationToken);
    }

    private async Task<int> KeptAsync()
    {
        await using CarinaDbContext reading = database.Open();

        return await reading.Set<LogLine>().CountAsync(line => line.Category == category, Cancel);
    }
}
