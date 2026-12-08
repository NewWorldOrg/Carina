using Carina.Infrastructure.Configuration;

namespace Carina.Infrastructure.Tests.Unit.Infra.Configuration;

[Trait("Category", "Unit")]
public sealed class DatabaseOptionsTests
{
    [Theory(DisplayName = "S-4: the host names of the connection are read without their ports, and a socket directory is not one")]
    [InlineData("Host=db.example.test;Database=carina", new[] { "db.example.test" })]
    [InlineData("Host=db-a.example.test:5433,db-b.example.test,[2001:db8::5]:5432;Database=carina", new[] { "db-a.example.test", "db-b.example.test", "2001:db8::5" })]
    [InlineData("Host=/run/postgresql;Database=carina", new string[0])]
    [InlineData("Database=carina", new string[0])]
    public void TheHostNamesOfTheConnectionAreRead(string connection, string[] hosts)
    {
        Assert.Equal(hosts, new DatabaseOptions { ConnectionString = connection }.HostNames());
    }

    [Fact(DisplayName = "S-4: no connection names no host")]
    public void NoConnectionNamesNoHost()
    {
        Assert.Empty(new DatabaseOptions().HostNames());
    }
}
