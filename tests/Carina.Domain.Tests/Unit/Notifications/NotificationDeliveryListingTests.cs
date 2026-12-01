using Carina.Domain.Notifications;

namespace Carina.Domain.Tests.Unit.Notifications;

[Trait("Category", "Unit")]
public sealed class NotificationDeliveryListingTests
{
    private static readonly DateTime Noon = new(2031, 6, 7, 12, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "FR-002: one row more than a page was read, so the page stops at its size and the next page carries on past its last row")]
    public void OneRowMoreThanAPageWasRead()
    {
        NoticeOnItsWay[] read = Read(4);

        NotificationDeliveryListing listing = NotificationDeliveryListing.Of(read, 3);

        Assert.Equal(read[..3], listing.Deliveries);
        NotificationDeliveryCursor next = Assert.IsType<NotificationDeliveryCursor>(listing.Next);
        Assert.Equal(NotificationDeliveryCursor.Past(read[2]), next);
        Assert.True(next.IsAheadOf(read[3]));
    }

    [Theory(DisplayName = "FR-002: no more rows than a page were read, so this is the last page and there is no next")]
    [InlineData(3)]
    [InlineData(2)]
    [InlineData(0)]
    public void NoMoreRowsThanAPageWereRead(int count)
    {
        NoticeOnItsWay[] read = Read(count);

        NotificationDeliveryListing listing = NotificationDeliveryListing.Of(read, 3);

        Assert.Equal(read, listing.Deliveries);
        Assert.Null(listing.Next);
    }

    private static NoticeOnItsWay[] Read(int count)
        => [.. Enumerable.Range(0, count).Select(minute => NotificationDeliveryCursorTests.Row(
            Noon.AddMinutes(-minute),
            Noon.AddMinutes(-minute),
            NotificationDeliveryId.New()))];
}
