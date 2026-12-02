using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace Carina.Domain.Notifications;

public sealed record NotificationDeliveryCursor
{
    private const string Version = "1";

    private const char Between = ':';

    private NotificationDeliveryCursor(DateTime occurredAt, DateTime queuedAt, NotificationDeliveryId id)
    {
        OccurredAt = occurredAt;
        QueuedAt = queuedAt;
        Id = id;
    }

    public DateTime OccurredAt { get; }

    public DateTime QueuedAt { get; }

    public NotificationDeliveryId Id { get; }

    public string Wire
        => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(string.Join(
            Between,
            Version,
            OccurredAt.Ticks.ToString(CultureInfo.InvariantCulture),
            QueuedAt.Ticks.ToString(CultureInfo.InvariantCulture),
            Id.Value.ToString("N", CultureInfo.InvariantCulture))));

    public static NotificationDeliveryCursor Past(NoticeOnItsWay row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new NotificationDeliveryCursor(
            DateTime.SpecifyKind(row.Notice.OccurredAt, DateTimeKind.Utc),
            DateTime.SpecifyKind(row.Delivery.QueuedAt, DateTimeKind.Utc),
            row.Delivery.Id);
    }

    public static NotificationDeliveryCursor? Read(string? wire)
    {
        if (Unwrapped(wire) is not { } inside)
        {
            return null;
        }

        return inside.Split(Between) is [Version, string occurred, string queued, string id]
            && Ticked(occurred) is { } occurredAt
            && Ticked(queued) is { } queuedAt
            && Identified(id) is { } delivery
                ? new NotificationDeliveryCursor(occurredAt, queuedAt, delivery)
                : null;
    }

    public bool IsAheadOf(NoticeOnItsWay row)
    {
        ArgumentNullException.ThrowIfNull(row);

        int occurred = row.Notice.OccurredAt.CompareTo(OccurredAt);
        int queued = row.Delivery.QueuedAt.CompareTo(QueuedAt);

        return occurred < 0
            || (occurred == 0 && queued < 0)
            || (occurred == 0 && queued == 0 && row.Delivery.Id.Value.CompareTo(Id.Value) < 0);
    }

    private static string? Unwrapped(string? wire)
    {
        if (string.IsNullOrWhiteSpace(wire) || !Base64Url.IsValid(wire))
        {
            return null;
        }

        return Encoding.UTF8.GetString(Base64Url.DecodeFromChars(wire));
    }

    private static DateTime? Ticked(string ticks)
        => long.TryParse(ticks, NumberStyles.None, CultureInfo.InvariantCulture, out long read)
            && read <= DateTime.MaxValue.Ticks
                ? new DateTime(read, DateTimeKind.Utc)
                : null;

    private static NotificationDeliveryId? Identified(string id)
        => Guid.TryParseExact(id, "N", out Guid read) && read != Guid.Empty ? new NotificationDeliveryId(read) : null;
}
