using Carina.Api.Services;

namespace Carina.Api.Responder.Logs;

public sealed record LogSettingsResponder(int? RetentionDays)
{
    public static LogSettingsResponder Of(LogSettingsRead read)
    {
        ArgumentNullException.ThrowIfNull(read);

        return new LogSettingsResponder(read.RetentionDays);
    }
}
