using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class HeardPlaceTests
{
    [Theory(DisplayName = "BR-CD-032: a place heard is the place to hear when both its ends lie within a tenth of a second")]
    [InlineData(600, 615, true)]
    [InlineData(600.1, 614.9, true)]
    [InlineData(600.11, 615, false)]
    [InlineData(600, 614.89, false)]
    [InlineData(600, 630, false)]
    public void APlaceHeardIsKnownAgain(double starts, double ends, bool same)
        => Assert.Equal(same, new HeardPlace(Seconds(600), Seconds(615), "声").Is(new PlaceToHear(Seconds(starts), Seconds(ends), PlaceToHearReason.InAdverts)));

    [Theory(DisplayName = "BR-CD-032: what was heard is kept without the letters no reader sees, and a place without words is one heard")]
    [InlineData(" このあとは \n", "このあとは", true)]
    [InlineData("声\0声\u001b", "声声", true)]
    [InlineData(" \r\n", "", false)]
    [InlineData("", "", false)]
    public void WhatWasHeardIsKeptAsRead(string text, string kept, bool words)
    {
        HeardPlace heard = new(TimeSpan.Zero, Seconds(15), text);

        Assert.Equal((kept, words), (heard.Text, heard.HasWords));
    }

    [Fact(DisplayName = "a place heard lies inside the recording and ends after it starts")]
    public void APlaceRunsForward()
    {
        Assert.Throws<ArgumentException>(() => new HeardPlace(Seconds(15), Seconds(15), string.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HeardPlace(Seconds(-1), Seconds(15), string.Empty));
        Assert.Throws<ArgumentNullException>(() => new HeardPlace(Seconds(1), Seconds(15), null!));
    }

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);
}
