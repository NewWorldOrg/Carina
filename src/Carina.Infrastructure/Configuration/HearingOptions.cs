using Carina.Infrastructure.Segments;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Carina.Infrastructure.Configuration;

public sealed class HearingOptions
{
    public const string Section = "Hearing";

    public string? Programme { get; set; }

    public string? Models { get; set; }

    public void ReadFrom(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        IConfigurationSection section = configuration.GetSection(Section);

        Programme = section[nameof(Programme)];
        Models = section[nameof(Models)];
    }

    public WordsHearingSettings Read()
        => new()
        {
            Programme = Absolute(Programme, nameof(Programme), WordsHearingSettings.InTheImage),
            Models = Absolute(Models, nameof(Models), WordsHearingSettings.ModelsBesideTheImage),
        };

    private static string Absolute(string? setting, string name, string otherwise)
    {
        if (string.IsNullOrWhiteSpace(setting))
        {
            return otherwise;
        }

        return setting.StartsWith('/')
            ? setting
            : throw new ArgumentException(
                $"{Section}:{name} is read where the process can reach it, and '{setting}' is not absolute.",
                name);
    }
}

public sealed class HearingValidation : IValidateOptions<HearingOptions>
{
    public ValidateOptionsResult Validate(string? name, HearingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        try
        {
            options.Read();
        }
        catch (ArgumentException refusal)
        {
            return ValidateOptionsResult.Fail(refusal.Message);
        }

        return ValidateOptionsResult.Success;
    }
}
