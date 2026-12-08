using System.ComponentModel.DataAnnotations;

using Npgsql;

namespace Carina.Infrastructure.Configuration;

public sealed class DatabaseOptions
{
    public const string ConnectionStringName = "Carina";

    [Required(ErrorMessage = "ConnectionStrings:Carina (environment variable ConnectionStrings__Carina) must be set.")]
    public string? ConnectionString { get; set; }

    public IReadOnlyList<string> HostNames()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return [];
        }

        string hosts = new NpgsqlConnectionStringBuilder(ConnectionString).Host ?? string.Empty;

        return
        [
            .. hosts
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(WithoutPort)
                .Where(host => host.Length > 0 && !host.StartsWith('/')),
        ];
    }

    private static string WithoutPort(string host)
    {
        if (host.StartsWith('['))
        {
            int closing = host.IndexOf(']', StringComparison.Ordinal);

            return closing > 0 ? host[1..closing] : host;
        }

        return host.Count(letter => letter == ':') is 1 ? host[..host.IndexOf(':', StringComparison.Ordinal)] : host;
    }
}
