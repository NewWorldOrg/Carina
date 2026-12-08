namespace Carina.Infrastructure.Hosting;

public static class FailureKind
{
    public const int DeepestFollowed = 8;

    public static string Of(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        List<string> chain = [];

        for (Exception? at = failure; at is not null && chain.Count < DeepestFollowed; at = at.InnerException)
        {
            chain.Add(at.GetType().FullName ?? at.GetType().Name);
        }

        return string.Join(" > ", chain);
    }
}
