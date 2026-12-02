namespace Carina.Domain.Notifications;

public sealed record NotificationDeliveryListing(IReadOnlyList<NoticeOnItsWay> Deliveries, NotificationDeliveryCursor? Next)
{
    public static NotificationDeliveryListing Of(IReadOnlyList<NoticeOnItsWay> read, int perPage)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(perPage);

        NoticeOnItsWay[] page = [.. read.Take(perPage)];

        return new NotificationDeliveryListing(
            page,
            read.Count > perPage ? NotificationDeliveryCursor.Past(page[^1]) : null);
    }
}
