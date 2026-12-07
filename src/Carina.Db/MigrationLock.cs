using System.Data;

using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Carina.Db;

public sealed class MigrationLock : IAsyncDisposable
{
    public const long Key = 5_243_197_610_001;

    public static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(10);

    public const string TakenOnItsOwnConnection =
        "The migration lock is held by the connection it opens and let go by closing it, so it is not taken on a connection that is already open.";

    private readonly CarinaDbContext context;

    private MigrationLock(CarinaDbContext context)
    {
        this.context = context;
    }

    public static async Task<MigrationLock> TakeAsync(CarinaDbContext context, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(error);

        if (context.Database.GetDbConnection().State is not ConnectionState.Closed)
        {
            throw new InvalidOperationException(TakenOnItsOwnConnection);
        }

        await context.Database.OpenConnectionAsync();

        bool taken = await context
            .Database.SqlQueryRaw<bool>($"SELECT pg_try_advisory_lock({Key}) AS \"Value\"")
            .SingleAsync();

        if (!taken)
        {
            await error.WriteLineAsync(
                $"Another --migrate holds the migration lock; waiting up to {WaitLimit.TotalMinutes:0} minutes for it to finish."
            );

            int? previousTimeout = context.Database.GetCommandTimeout();
            context.Database.SetCommandTimeout(WaitLimit);

            try
            {
                await context.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_lock({Key})");
            }
            finally
            {
                context.Database.SetCommandTimeout(previousTimeout);
            }
        }

        return new MigrationLock(context);
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection held = (NpgsqlConnection)context.Database.GetDbConnection();

        await context.Database.CloseConnectionAsync();
        NpgsqlConnection.ClearPool(held);
    }
}
