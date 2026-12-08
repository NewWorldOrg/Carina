namespace Carina.Api.Common;

public sealed record FailedAnswers(long Answers, long NotWrittenDown);

public enum RouteTelling
{
    Quiet = 0,

    Anew = 1,

    Again = 2,
}

public sealed record RouteFailure(RouteTelling Telling, long Answers, TimeSpan Over);

public sealed class FailingRoutes(int mostRemembered, TimeProvider clock)
{
    public const int MostKindsRememberedForARoute = 8;

    public static readonly TimeSpan ToldAgainAfter = TimeSpan.FromDays(1);

    private readonly Dictionary<(string Method, string Route), Failing> failing = [];

    private readonly Lock turn = new();

    private int remembered;

    public bool Any => Volatile.Read(ref remembered) > 0;

    public RouteFailure FailsWith(string method, string route, int status)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(route);

        DateTimeOffset now = clock.GetUtcNow();

        lock (turn)
        {
            if (Held(method, route, now) is not { } held)
            {
                return new RouteFailure(RouteTelling.Quiet, 1, TimeSpan.Zero);
            }

            return held.Note(held.Statuses, status, now);
        }
    }

    public RouteFailure Throws(string method, string route, string kind)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(kind);

        DateTimeOffset now = clock.GetUtcNow();

        lock (turn)
        {
            if (Held(method, route, now) is not { } held)
            {
                return new RouteFailure(RouteTelling.Anew, 1, TimeSpan.Zero);
            }

            if (held.Kinds.Count >= MostKindsRememberedForARoute && !held.Kinds.ContainsKey(kind))
            {
                held.Kinds.Clear();
            }

            return held.Note(held.Kinds, kind, now);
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

    private Failing? Held(string method, string route, DateTimeOffset now)
    {
        if (failing.TryGetValue((method, route), out Failing? held))
        {
            return held;
        }

        if (failing.Count >= mostRemembered)
        {
            return null;
        }

        held = new Failing(now);
        failing[(method, route)] = held;
        Volatile.Write(ref remembered, failing.Count);

        return held;
    }

    private sealed class Failing(DateTimeOffset since)
    {
        public Dictionary<int, DateTimeOffset> Statuses { get; } = [];

        public Dictionary<string, DateTimeOffset> Kinds { get; } = new(StringComparer.Ordinal);

        public long Answers { get; private set; }

        public long NotWrittenDown { get; private set; }

        public RouteFailure Note<TKey>(Dictionary<TKey, DateTimeOffset> told, TKey key, DateTimeOffset now)
            where TKey : notnull
        {
            Answers++;

            RouteTelling telling = Telling(told, key, now);

            NotWrittenDown += telling is RouteTelling.Quiet ? 1 : 0;

            return new RouteFailure(telling, Answers, now - since);
        }

        private static RouteTelling Telling<TKey>(Dictionary<TKey, DateTimeOffset> told, TKey key, DateTimeOffset now)
            where TKey : notnull
        {
            if (told.TryGetValue(key, out DateTimeOffset at) && now - at < ToldAgainAfter)
            {
                return RouteTelling.Quiet;
            }

            RouteTelling telling = told.ContainsKey(key) ? RouteTelling.Again : RouteTelling.Anew;
            told[key] = now;

            return telling;
        }
    }
}
