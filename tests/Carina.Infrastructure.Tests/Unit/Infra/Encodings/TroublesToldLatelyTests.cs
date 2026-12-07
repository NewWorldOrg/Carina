using Carina.Infrastructure.Encodings;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class TroublesToldLatelyTests
{
    private const string Trouble = "an artefact is out of place";

    private readonly HandTurnedClock clock = new(new DateTimeOffset(2026, 9, 5, 4, 0, 0, TimeSpan.Zero));

    [Fact(DisplayName = "a trouble is news the first time it is told of a subject, and not again while it lasts, however many looks fall in between")]
    public void ATroubleIsNewsOnce()
    {
        var told = new TroublesToldLately(clock);
        Guid subject = Guid.NewGuid();

        Assert.True(told.IsNews(Trouble, subject));
        Assert.False(told.IsNews(Trouble, subject));
        clock.Turn(TroublesToldLately.ToldAgainAfter - TimeSpan.FromSeconds(1));
        Assert.False(told.IsNews(Trouble, subject));
        Assert.True(told.IsNews("another trouble", subject));
        Assert.True(told.IsNews(Trouble, Guid.NewGuid()));
    }

    [Fact(DisplayName = "a trouble that still lasts a day after it was told is news again, and one that was cleared is news the next time it comes")]
    public void ATroubleIsNewsAgainAfterADayOrOnceCleared()
    {
        var told = new TroublesToldLately(clock);
        Guid lasting = Guid.NewGuid();
        Guid cleared = Guid.NewGuid();
        told.IsNews(Trouble, lasting);
        told.IsNews(Trouble, cleared);

        Assert.True(told.Cleared(Trouble, cleared));
        Assert.False(told.Cleared(Trouble, cleared));
        Assert.True(told.IsNews(Trouble, cleared));

        clock.Turn(TroublesToldLately.ToldAgainAfter);

        Assert.True(told.IsNews(Trouble, lasting));
    }

    [Fact(DisplayName = "a trouble that goes on for another reason is news again, each reason once a day, and clearing the trouble forgets every reason it was told for")]
    public void ATroubleThatGoesOnForAnotherReasonIsNewsAgain()
    {
        TroublesToldLately told = new(clock);
        Guid subject = Guid.NewGuid();

        Assert.True(told.IsNews(Trouble, subject, "TimeoutException"));
        Assert.False(told.IsNews(Trouble, subject, "TimeoutException"));
        Assert.True(told.IsNews(Trouble, subject, "InvalidOperationException"));
        Assert.False(told.IsNews(Trouble, subject, "TimeoutException"));
        Assert.False(told.IsNews(Trouble, subject, "InvalidOperationException"));

        Assert.True(told.Cleared(Trouble, subject));
        Assert.Equal(0, told.Held);
        Assert.True(told.IsNews(Trouble, subject, "TimeoutException"));

        clock.Turn(TroublesToldLately.ToldAgainAfter);

        Assert.True(told.IsNews(Trouble, subject, "TimeoutException"));
    }

    [Fact(DisplayName = "what was told of subjects that are never looked at again is forgotten after a day, so the memory does not grow without end")]
    public void WhatWasToldLongAgoIsForgotten()
    {
        var told = new TroublesToldLately(clock);

        for (int subject = 0; subject < 50; subject++)
        {
            told.IsNews(Trouble, Guid.NewGuid());
        }

        Assert.Equal(50, told.Held);

        clock.Turn(TroublesToldLately.ToldAgainAfter);
        told.IsNews(Trouble, Guid.NewGuid());

        Assert.Equal(1, told.Held);
    }
}
