namespace Carina.Api.Common;

public sealed record FailedAnswers(long Answers, long NotWrittenDown);

public sealed class FailingRoutes(int mostRemembered)
{
    public const int MostKindsRememberedForARoute = 8;

    private readonly Dictionary<(string Method, string Route), Failing> failing = [];

    private readonly Lock turn = new();

    private int remembered;

    public bool Any => Volatile.Read(ref remembered) > 0;

    public bool FailsAnew(string method, string route, int status)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(route);

        lock (turn)
        {
            if (Held(method, route) is not { } held)
            {
                return false;
            }

            held.Answers++;

            bool anew = held.Statuses.Add(status);

            held.NotWrittenDown += anew ? 0 : 1;

            return anew;
        }
    }

    public bool ThrowsAnew(string method, string route, string kind)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(kind);

        lock (turn)
        {
            if (Held(method, route) is not { } held)
            {
                return true;
            }

            held.Answers++;

            if (held.Kinds.Count >= MostKindsRememberedForARoute && !held.Kinds.Contains(kind))
            {
                held.Kinds.Clear();
            }

            bool anew = held.Kinds.Add(kind);

            held.NotWrittenDown += anew ? 0 : 1;

            return anew;
        }
    }

    public FailedAnswers? AnswersAgain(string method, string route)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(route);

        lock (turn)
        {
            if (!failing.Remove((method, route), out Failing? held))
            {
                return null;
            }

            Volatile.Write(ref remembered, failing.Count);

            return new FailedAnswers(held.Answers, held.NotWrittenDown);
        }
    }

    private Failing? Held(string method, string route)
    {
        if (failing.TryGetValue((method, route), out Failing? held))
        {
            return held;
        }

        if (failing.Count >= mostRemembered)
        {
            return null;
        }

        held = new Failing();
        failing[(method, route)] = held;
        Volatile.Write(ref remembered, failing.Count);

        return held;
    }

    private sealed class Failing
    {
        public HashSet<int> Statuses { get; } = [];

        public HashSet<string> Kinds { get; } = new(StringComparer.Ordinal);

        public long Answers { get; set; }

        public long NotWrittenDown { get; set; }
    }
}
