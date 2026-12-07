namespace Carina.Api.Common;

public sealed class FailingRoutes(int mostRemembered)
{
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
            if (!failing.TryGetValue((method, route), out Failing? held))
            {
                if (failing.Count >= mostRemembered)
                {
                    return false;
                }

                held = new Failing();
                failing[(method, route)] = held;
                Volatile.Write(ref remembered, failing.Count);
            }

            held.Answers++;

            return held.Statuses.Add(status);
        }
    }

    public long? AnswersAgain(string method, string route)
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

            return held.Answers;
        }
    }

    private sealed class Failing
    {
        public HashSet<int> Statuses { get; } = [];

        public long Answers { get; set; }
    }
}
