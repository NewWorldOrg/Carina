using System.Globalization;

using MySqlConnector;

namespace Carina.Infrastructure.Migration;

public static class MigrationSourceFault
{
    public static string Named(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        return failure is MySqlException refused
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{nameof(MySqlException)} {(int)refused.ErrorCode} {refused.ErrorCode}")
            : failure.GetType().Name;
    }
}
