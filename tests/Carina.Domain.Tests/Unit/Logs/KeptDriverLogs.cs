using Carina.Domain.Driver;

using Puppis.Contracts;

namespace Carina.Domain.Tests.Unit.Logs;

public sealed class KeptDriverLogs
{
    private static readonly DateTimeOffset Noon = new(2031, 3, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly Dictionary<string, List<DriverLogLineDto>> held = [];

    private readonly List<string> earlier = [];

    private string current = string.Empty;

    private Func<string, long, bool>? stopOnce;

    public void StopOnceWhen(Func<string, long, bool> asked) => stopOnce = asked;

    public bool Holds(string bootId) => held.ContainsKey(bootId);

    public void Earlier(string bootId, int lines)
    {
        earlier.Add(bootId);
        held[bootId] = [.. Lines(bootId, 1, lines)];
    }

    public void Current(string bootId, int lines)
    {
        current = bootId;
        held[bootId] = [.. Lines(bootId, 1, lines)];
    }

    public void More(string bootId, int lines)
    {
        List<DriverLogLineDto> boot = held[bootId];
        long last = boot is [.., DriverLogLineDto newest] ? newest.Seq : 0;

        boot.AddRange(Lines(bootId, last + 1, lines));
    }

    public static IReadOnlyList<string> Said(string bootId, int lines)
        => [.. Enumerable.Range(1, lines).Select(seq => $"{bootId} {seq}")];

    public DriverCall<DriverLogsDto> Unnamed(long after, int limit)
        => DriverCall<DriverLogsDto>.Reached(new DriverLogsDto
        {
            BootId = current,
            PreviousBoots = [.. earlier],
            Lines = [.. held[current].Where(line => line.Seq > after).Take(limit)],
        });

    public DriverCall<DriverLogsDto> Named(string bootId, long after, int limit)
    {
        if (stopOnce is { } stop && stop(bootId, after))
        {
            stopOnce = null;

            throw new OperationCanceledException("The application stopped while it was reading.");
        }

        if (!held.TryGetValue(bootId, out List<DriverLogLineDto>? boot))
        {
            return Answer(bootId, []);
        }

        boot.RemoveAll(line => line.Seq <= after);

        if (bootId != current && boot.Count is 0)
        {
            earlier.Remove(bootId);
            held.Remove(bootId);
        }

        return Answer(bootId, [.. boot.Where(line => line.Seq > after).Take(limit)]);
    }

    private DriverCall<DriverLogsDto> Answer(string bootId, IReadOnlyList<DriverLogLineDto> lines)
        => DriverCall<DriverLogsDto>.Reached(new DriverLogsDto
        {
            BootId = bootId,
            PreviousBoots = [.. earlier],
            Lines = lines,
        });

    private static IEnumerable<DriverLogLineDto> Lines(string bootId, long from, int count)
        => Enumerable.Range(0, count).Select(index => new DriverLogLineDto
        {
            Seq = from + index,
            At = Noon.AddSeconds(from + index),
            Level = DriverLogLevel.Information,
            Category = "Made.Up.Tuning",
            Message = $"{bootId} {from + index}",
        });
}
