using Carina.Domain.Notifications;

namespace Carina.Infrastructure.Notifications;

public sealed class PushMessages(PushServerKey key, NoticeLinkBase links, TimeProvider clock)
{
    public string? PublishedKey() => PublishedKey(out _);

    public string? PublishedKey(out Exception? unusable)
    {
        try
        {
            unusable = null;

            return key.PublicKey();
        }
        catch (Exception caught) when (caught is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            unusable = caught;

            return null;
        }
    }

    public bool CanSign() => PublishedKey() is not null;

    public bool CanSign(out Exception? unusable) => PublishedKey(out unusable) is not null;

    public PushMessage Telling(PushSubscription subscription, Notice notice, PushHandling handling)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(notice);
        ArgumentNullException.ThrowIfNull(handling);

        return new PushMessage(PushPayload.For(notice), SignedFor(subscription), handling);
    }

    public PushMessage Trying(PushSubscription subscription, string title, string body, string path)
    {
        ArgumentNullException.ThrowIfNull(subscription);

        return new PushMessage(PushPayload.For(title, body, path, id: null), SignedFor(subscription), PushHandling.Usual);
    }

    private string SignedFor(PushSubscription subscription)
        => key.AuthorizationFor(subscription.Audience, links.Origin, clock.GetUtcNow());
}
