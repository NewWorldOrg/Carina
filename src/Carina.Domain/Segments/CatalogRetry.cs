using Carina.Domain.Base;

namespace Carina.Domain.Segments;

public static class CatalogRetry
{
    public const int MostRetries = LearningExtraction.MostRetries;

    public static readonly TimeSpan FirstPause = TimeSpan.FromHours(1);

    public static bool GivesUpAfter(int failures) => failures > MostRetries;

    public static DateTime? After(int failures, DateTime failedAt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(failures);

        DateTime failed = UtcTimes.Required(failedAt, nameof(failedAt));

        return GivesUpAfter(failures) ? null : failed + (FirstPause * (1 << (failures - 1)));
    }
}
