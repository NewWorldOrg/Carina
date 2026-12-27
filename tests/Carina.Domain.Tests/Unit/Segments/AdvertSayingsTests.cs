using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class AdvertSayingsTests
{
    [Theory(DisplayName = "BR-CD-035: a programme thanks its sponsors as a whole, and one company alone is not thanked by it")]
    [InlineData("この番組はご覧のスポンサーの提供でお送りします", true)]
    [InlineData("毎日を楽しく、架空商店と、ご覧の スポンサーの提供で、お送りしました。", true)]
    [InlineData("架空商店の提供でお送りしました", false)]
    [InlineData("架空商店は大会のスポンサーです", false)]
    [InlineData("", false)]
    public void SponsorsAreThankedAsAWhole(string heard, bool thanked) => Assert.Equal(thanked, AdvertSayings.ThankTheSponsors(heard));

    [Theory(DisplayName = "BR-CD-036: goods are sold by phone when a price and a way to call are both told")]
    [InlineData("今だけ12,345円。0120-000-000まで", true)]
    [InlineData("１２３円、０１２０の０００の０００", true)]
    [InlineData("0,120-000-000番、三千円", true)]
    [InlineData("三万円、0570-000-000", true)]
    [InlineData("一億円、0800-000-0000", true)]
    [InlineData("99円、フリーダイヤルで", true)]
    [InlineData("99円、フリーコールで", true)]
    [InlineData("0120-000-000まで", false)]
    [InlineData("今だけ12,345円", false)]
    [InlineData("円い窓、0120-000-000", false)]
    [InlineData("入館料は10,800円です", false)]
    [InlineData("合わせて10,120円", false)]
    [InlineData("合わせて50,570円", false)]
    [InlineData("0800円", false)]
    [InlineData("10,800円、0800-000-0000", true)]
    [InlineData("", false)]
    public void APriceAndAWayToCallSell(string heard, bool sells) => Assert.Equal(sells, AdvertSayings.SellByPhone(heard));
}
