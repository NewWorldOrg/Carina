using System.Net;
using System.Net.Sockets;

using Carina.Infrastructure.Migration;

namespace Carina.Infrastructure.Tests.Unit.Infra.Migration;

[Trait("Category", "Unit")]
public sealed class MySqlMigrationSourceConnectionTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact]
    public async Task ASourceWhereNothingListensIsSaidWithTheNumberOfTheFailureAndNothingOfHowItWasReached()
    {
        int port = APortNothingListensOn();
        string supplied = $"Server=127.0.0.1;Port={port};Database=replaced;Uid=a-made-up-reader;Pwd=a-made-up-word;ConnectionTimeout=5";

        Assert.True(MigrationSourceSettings.TryRead(
            name => name == MigrationSourceSettings.ConnectionVariable ? supplied : null,
            out MigrationSourceSettings? settings,
            out _));

        MigrationSourceUnreadableException refused = await Assert.ThrowsAsync<MigrationSourceUnreadableException>(
            () => new MySqlMigrationSourceConnection(settings!).OpenAsync(Cancel));

        Assert.Equal(
            "The system being replaced could not be reached with what "
            + $"{MigrationSourceSettings.ConnectionVariable} holds (MySqlException 1042 UnableToConnectToHost).",
            refused.Message);
        Assert.Null(refused.InnerException);
    }

    private static int APortNothingListensOn()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        return port;
    }
}
