using Microsoft.Extensions.Options;

namespace Carina.Api.Common;

public static class UnusableSettings
{
    public const string NothingWasServed = "Nothing was served. Fix the settings above and start again.";

    public const int ExitCode = 78;

    public static IReadOnlyList<string>? NamedBy(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        return failure switch
        {
            OptionsValidationException one => [one.Message],
            AggregateException several when AllAreSettings(several) => [.. Each(several).Select(each => each.Message)],
            _ => null,
        };
    }

    private static bool AllAreSettings(AggregateException several)
        => Each(several) is { Count: > 0 } each && each.All(one => one is OptionsValidationException);

    private static IReadOnlyList<Exception> Each(AggregateException several) => several.Flatten().InnerExceptions;
}
