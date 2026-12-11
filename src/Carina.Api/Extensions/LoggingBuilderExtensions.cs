using Carina.Infrastructure.Logs;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Console;

namespace Carina.Api.Extensions;

public static class LoggingBuilderExtensions
{
    public const string LineTimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z' ";

    public static readonly IReadOnlyList<string> CategoriesThatNameTheRequestPath =
    [
        "Microsoft.AspNetCore.Hosting.Diagnostics",
        "Microsoft.AspNetCore.Routing.Matching",
    ];

    public static readonly IReadOnlyList<string> CategoriesThatNameTheAddressCalled =
    [
        "System.Net.Http",
    ];

    public const string TheFramework = "Microsoft.AspNetCore";

    public static readonly IReadOnlyList<string> CategoriesWithNothingToRead =
    [
        "Microsoft.AspNetCore.Routing.EndpointMiddleware",
        "Microsoft.AspNetCore.Mvc.Infrastructure",
        "Microsoft.AspNetCore.Mvc.StatusCodeResult",
        "Microsoft.EntityFrameworkCore.Database.Command",
        "Microsoft.AspNetCore.Cors.Infrastructure.CorsMiddleware",
    ];

    private static readonly IReadOnlyList<string> CategoriesKeptToWarnings =
    [
        .. CategoriesThatNameTheRequestPath,
        .. CategoriesThatNameTheAddressCalled,
        .. CategoriesWithNothingToRead,
    ];

    public static ILoggingBuilder AddConsoleLinesWithTheirTime(this ILoggingBuilder logging)
    {
        ArgumentNullException.ThrowIfNull(logging);

        return logging.AddSimpleConsole(line =>
        {
            line.TimestampFormat = LineTimeFormat;
            line.UseUtcTimestamp = true;
        });
    }

    public static ILoggingBuilder KeepLinesInTheDatabase(this ILoggingBuilder logging)
    {
        ArgumentNullException.ThrowIfNull(logging);

        logging.Services.TryAddSingleton<LogLineBuffer>();
        logging.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, LogLineLoggerProvider>());

        return logging;
    }

    public static ILoggingBuilder KeepRequestLinesOut(this ILoggingBuilder logging)
    {
        ArgumentNullException.ThrowIfNull(logging);

        logging.Services.PostConfigure<LoggerFilterOptions>(KeepRequestLinesOut);

        return logging;
    }

    private static void KeepRequestLinesOut(LoggerFilterOptions options)
    {
        if (!options.Rules.Any(SaysHowMuchOfTheFrameworkIsWritten))
        {
            options.Rules.Insert(0, new LoggerFilterRule(null, TheFramework, AtMostWarnings(WrittenByDefault(options)), null));
        }

        LoggerFilterRule[] loosening = [.. options.Rules.Where(NamesTheRequestPath)];
        string?[] providers =
        [
            null,
            .. options.Rules.Select(rule => rule.ProviderName).OfType<string>().Distinct(StringComparer.Ordinal),
        ];

        foreach (LoggerFilterRule rule in loosening)
        {
            options.Rules.Remove(rule);
            options.Rules.Add(new LoggerFilterRule(rule.ProviderName, rule.CategoryName, AtMostWarnings(rule.LogLevel), rule.Filter));
        }

        foreach (string? provider in providers)
        {
            foreach (string category in CategoriesKeptToWarnings)
            {
                options.Rules.Add(new LoggerFilterRule(provider, category, LogLevel.Warning, null));
            }
        }
    }

    private static LogLevel WrittenByDefault(LoggerFilterOptions options)
        => options.Rules.LastOrDefault(rule => rule is { ProviderName: null, CategoryName: null, Filter: null })?.LogLevel
           ?? options.MinLevel;

    private static bool SaysHowMuchOfTheFrameworkIsWritten(LoggerFilterRule rule)
        => rule is { ProviderName: null, CategoryName: { } category }
           && TheFramework.StartsWith(category.TrimEnd('*'), StringComparison.OrdinalIgnoreCase);

    private static bool NamesTheRequestPath(LoggerFilterRule rule)
        => rule.CategoryName is { } category
           && CategoriesKeptToWarnings.Any(kept => category.StartsWith(kept, StringComparison.OrdinalIgnoreCase));

    private static LogLevel AtMostWarnings(LogLevel? level)
        => level is { } said && said > LogLevel.Warning ? said : LogLevel.Warning;
}
