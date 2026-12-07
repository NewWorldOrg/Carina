using Carina.Api.Common;
using Carina.Domain.Notifications;

namespace Carina.Api.Services;

public sealed record NotificationSettingsRead(int NotifyLeadMinutes, bool PublicOriginKnown);

public sealed class NotificationSettingsService(
    INotificationSettingsRepository settings,
    NoticeLinkBase links,
    TimeProvider clock,
    ILogger<NotificationSettingsService> logger)
{
    private static readonly string BadLead
        = $"A notice of a programme is sent {string.Join(", ", NotificationSettings.LeadMinutesOffered)} minutes before it begins.";

    public async Task<ServiceResult<NotificationSettingsRead>> ReadAsync(CancellationToken cancellationToken)
        => ServiceResult<NotificationSettingsRead>.Success(
            Read(NotificationSettings.LeadMinutesOver(await settings.ReadAsync(cancellationToken))));

    public async Task<ServiceResult<NotificationSettingsRead, NotificationFailure>> ChangeAsync(
        int? notifyLeadMinutes,
        CancellationToken cancellationToken)
    {
        if (notifyLeadMinutes is not { } minutes || !NotificationSettings.Offers(minutes))
        {
            return ServiceResult<NotificationSettingsRead, NotificationFailure>.Failure(BadLead, NotificationFailure.Refused);
        }

        await settings.SaveAsync(NotificationSettings.Set(minutes, clock.GetUtcNow().UtcDateTime), cancellationToken);

        logger.LogInformation("Notices of programmes are sent {Minutes} minute(s) before they begin from now on.", minutes);

        return ServiceResult<NotificationSettingsRead, NotificationFailure>.Success(Read(minutes));
    }

    private NotificationSettingsRead Read(int minutes) => new(minutes, links.IsKnown);
}
