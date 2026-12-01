using System.Buffers.Text;
using System.Text;

using Carina.Domain.Notifications;

namespace Carina.Domain.Tests.Unit.Notifications;

[Trait("Category", "Unit")]
public sealed class NotificationDeliveryCursorTests
{
    private static readonly DateTime Noon = new(2031, 6, 7, 12, 0, 0, DateTimeKind.Utc);

    private static readonly NotificationDeliveryId Middle = new(Guid.Parse("7f000000-0000-4000-8000-000000000000"));

    private static readonly NotificationDeliveryId Lower = new(Guid.Parse("10000000-0000-4000-8000-000000000000"));

    private static readonly NotificationDeliveryId Higher = new(Guid.Parse("e0000000-0000-4000-8000-000000000000"));

    [Fact(DisplayName = "FR-002: a position read back from what it was written as is the same position")]
    public void APositionReadBackFromWhatItWasWrittenAsIsTheSamePosition()
    {
        NotificationDeliveryCursor written = NotificationDeliveryCursor.Past(Row(Noon.AddTicks(10), Noon.AddTicks(20), Middle));

        NotificationDeliveryCursor read = Assert.IsType<NotificationDeliveryCursor>(NotificationDeliveryCursor.Read(written.Wire));

        Assert.Equal(Noon.AddTicks(10), read.OccurredAt);
        Assert.Equal(DateTimeKind.Utc, read.OccurredAt.Kind);
        Assert.Equal(Noon.AddTicks(20), read.QueuedAt);
        Assert.Equal(DateTimeKind.Utc, read.QueuedAt.Kind);
        Assert.Equal(Middle, read.Id);
        Assert.Equal(written.Wire, read.Wire);
    }

    [Fact(DisplayName = "FR-002: a position stands at when the row's notice occurred, when the row was queued and the row's id")]
    public void APositionStandsAtTheRowItWasTakenFrom()
    {
        NotificationDeliveryCursor past = NotificationDeliveryCursor.Past(Row(Noon, Noon.AddSeconds(3), Middle));

        Assert.Equal(Noon, past.OccurredAt);
        Assert.Equal(Noon.AddSeconds(3), past.QueuedAt);
        Assert.Equal(Middle, past.Id);
    }

    [Fact(DisplayName = "FR-002: a position is written in letters a query string carries as they are")]
    public void APositionIsWrittenInLettersAQueryStringCarriesAsTheyAre()
        => Assert.Matches("^[A-Za-z0-9_-]+$", NotificationDeliveryCursor.Past(Row(Noon, Noon, Middle)).Wire);

    [Theory(DisplayName = "FR-002: something that is not a position written here is not read as one")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("not a position")]
    [InlineData("%%%")]
    public void SomethingThatIsNotAPositionIsNotReadAsOne(string? wire)
        => Assert.Null(NotificationDeliveryCursor.Read(wire));

    [Theory(DisplayName = "FR-002: a position whose parts are not the ones written here is not read as one")]
    [InlineData("2:640000000000000000:640000000000000000:7f000000000040008000000000000000")]
    [InlineData("1:-1:640000000000000000:7f000000000040008000000000000000")]
    [InlineData("1:640000000000000000:noon:7f000000000040008000000000000000")]
    [InlineData("1:99999999999999999999:640000000000000000:7f000000000040008000000000000000")]
    [InlineData("1:640000000000000000:640000000000000000:not-an-id")]
    [InlineData("1:640000000000000000:640000000000000000:00000000000000000000000000000000")]
    [InlineData("1:640000000000000000:640000000000000000")]
    [InlineData("1:640000000000000000:640000000000000000:7f000000000040008000000000000000:more")]
    public void APositionWhosePartsAreNotTheOnesWrittenHereIsNotReadAsOne(string inside)
        => Assert.Null(NotificationDeliveryCursor.Read(Base64Url.EncodeToString(Encoding.UTF8.GetBytes(inside))));

    [Fact(DisplayName = "FR-002: a delivery whose notice occurred earlier comes after the position, and one whose notice occurred later does not")]
    public void ADeliveryWhoseNoticeOccurredEarlierComesAfterThePosition()
    {
        NotificationDeliveryCursor past = NotificationDeliveryCursor.Past(Row(Noon, Noon, Middle));

        Assert.True(past.IsAheadOf(Row(Noon.AddTicks(-10), Noon.AddMinutes(5), Higher)));
        Assert.False(past.IsAheadOf(Row(Noon.AddTicks(10), Noon.AddMinutes(-5), Lower)));
    }

    [Fact(DisplayName = "FR-002: between deliveries whose notices occurred at the same moment, the one queued earlier comes after the position")]
    public void BetweenDeliveriesOfTheSameMomentTheOneQueuedEarlierComesAfter()
    {
        NotificationDeliveryCursor past = NotificationDeliveryCursor.Past(Row(Noon, Noon, Middle));

        Assert.True(past.IsAheadOf(Row(Noon, Noon.AddTicks(-10), Higher)));
        Assert.False(past.IsAheadOf(Row(Noon, Noon.AddTicks(10), Lower)));
    }

    [Fact(DisplayName = "FR-002: between deliveries that share both moments, the one with the lower id comes after the position, and the delivery the position was taken from does not")]
    public void BetweenDeliveriesThatShareBothMomentsTheLowerIdComesAfter()
    {
        NotificationDeliveryCursor past = NotificationDeliveryCursor.Past(Row(Noon, Noon, Middle));

        Assert.True(past.IsAheadOf(Row(Noon, Noon, Lower)));
        Assert.False(past.IsAheadOf(Row(Noon, Noon, Higher)));
        Assert.False(past.IsAheadOf(Row(Noon, Noon, Middle)));
    }

    [Fact(DisplayName = "FR-002: a position taken from a delivery to one destination places the deliveries to every other destination in the same order")]
    public void APositionPlacesTheDeliveriesToEveryOtherDestinationInTheSameOrder()
    {
        NotificationDestinationId slack = NotificationDestinationId.New();
        NotificationDestinationId discord = NotificationDestinationId.New();
        NotificationDeliveryCursor past = NotificationDeliveryCursor.Past(Row(Noon, Noon, Middle, slack));

        Assert.True(past.IsAheadOf(Row(Noon, Noon, Lower, discord)));
        Assert.False(past.IsAheadOf(Row(Noon, Noon, Higher, discord)));
        Assert.True(past.IsAheadOf(Row(Noon.AddTicks(-1), Noon.AddMinutes(1), Higher, discord)));
        Assert.False(past.IsAheadOf(Row(Noon.AddTicks(1), Noon, Lower, discord)));
    }

    internal static NoticeOnItsWay Row(
        DateTime occurredAt,
        DateTime queuedAt,
        NotificationDeliveryId id,
        NotificationDestinationId? destination = null)
    {
        Notice notice = Notice.Take(
            NoticeId.New(),
            NoticeKind.RecordingCompleted,
            Guid.NewGuid(),
            occurredAt,
            new NoticeWords("録画が終わりました", "作り物の番組", Link: null),
            occurredAt);

        return new NoticeOnItsWay(
            NotificationDelivery.Queue(id, notice.Id, destination ?? NotificationDestinationId.New(), queuedAt),
            notice);
    }
}
