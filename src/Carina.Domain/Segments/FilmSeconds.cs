namespace Carina.Domain.Segments;

public sealed class FilmSeconds
{
    public const float Near = 3;

    public const float LeastMoved = 1;

    public const int SettledFor = 3;

    public const int UnlikeThatEndIt = 8;

    public const int MostStillBeside = 5;

    public static readonly TimeSpan Step = TimeSpan.FromSeconds(0.05);

    public static readonly int InASecond = (int)(TimeSpan.FromSeconds(1) / Step);

    private const int Alike = 1;

    private const int Unlike = -1;

    private readonly float[] here;

    private readonly float[] there;

    private readonly bool[] near;

    private readonly int[] worths;

    private readonly int[] cuts;

    private FilmSeconds(float[] here, float[] there, bool[] near, int[] worths, int[] cuts)
    {
        this.here = here;
        this.there = there;
        this.near = near;
        this.worths = worths;
        this.cuts = cuts;
    }

    private FilmSeconds Backwards
        => new([.. here.Reverse()], [.. there.Reverse()], [.. near.Reverse()], [.. worths.Reverse()], [.. cuts.Reverse().Select(cut => near.Length - cut)]);

    public static FilmSeconds Of(float[] here, float[] there, int[] cutInBoth, float usualDifference, Func<int, bool> isAnAdvert)
    {
        ArgumentNullException.ThrowIfNull(here);
        ArgumentNullException.ThrowIfNull(there);
        ArgumentNullException.ThrowIfNull(cutInBoth);
        ArgumentNullException.ThrowIfNull(isAnAdvert);

        bool[] near = [.. here.Zip(there, (one, other) => MathF.Abs(other - one - usualDifference) <= Near)];
        int seconds = here.Length / InASecond;
        int[] worths = [.. Enumerable.Range(0, seconds).Select(second => isAnAdvert(second) ? -seconds - 1 : Compared(here, there, near, second * InASecond))];

        return new FilmSeconds(here, there, near, worths, [.. cutInBoth.Where(cut => cut > 0 && cut < here.Length)]);
    }

    public IReadOnlyList<(int First, int End, int Alike, int Worth)> Films()
    {
        FilmSeconds backwards = Backwards;

        return
        [
            .. BestStretch.Each(worths, UnlikeThatEndIt).Select(film => (
                Edge(film.First),
                near.Length - backwards.Edge(worths.Length - film.End),
                worths[film.First..film.End].Count(worth => worth is Alike),
                film.Worth)),
        ];
    }

    private static int Compared(float[] here, float[] there, bool[] near, int from)
    {
        ReadOnlySpan<float> one = here.AsSpan(from, InASecond);
        ReadOnlySpan<float> other = there.AsSpan(from, InASecond);
        float oneMean = FilmLight.Mean(one);
        float otherMean = FilmLight.Mean(other);
        float together = FilmLight.Together(one, other) - (oneMean * otherMean * InASecond);
        FilmLikeness moves = FilmLight.Compared(together, FilmLight.Spread(one, oneMean), FilmLight.Spread(other, otherMean), InASecond, LeastMoved);

        return (moves, near.AsSpan(from, InASecond).Contains(false)) switch
        {
            (FilmLikeness.Alike, _) or (FilmLikeness.Unlike, false) => Alike,
            (FilmLikeness.Untold, false) => 0,
            _ => Unlike,
        };
    }

    private static bool Moves(float[] light) => FilmLight.Moves(FilmLight.Spread(light, FilmLight.Mean(light)), light.Length);

    private int Edge(int first)
    {
        int alikeFrom = AlikeFrom(first);
        int cut = Array.Find(cuts, cut => cut >= alikeFrom - InASecond);
        bool isItsEdge = cut > 0 && cut <= (first + MostStillBeside) * InASecond && !MovesBetween(alikeFrom, cut - 1);

        return isItsEdge ? cut : alikeFrom;
    }

    private bool MovesBetween(int from, int to) => to > from && here[from..to].Chunk(InASecond).Concat(there[from..to].Chunk(InASecond)).Any(Moves);

    private int AlikeFrom(int first)
    {
        int second = first;

        while (second > 0 && first - second < MostStillBeside && worths[second - 1] is 0)
        {
            second--;
        }

        int from = second * InASecond;
        int earliest = second > 0 && worths[second - 1] is Unlike ? from - InASecond : from;
        int edge = from;

        while (edge > earliest && near[edge - 1])
        {
            edge--;
        }

        return edge < from ? edge : Enumerable.Range(from, InASecond).FirstOrDefault(IsSettled, from);
    }

    private bool IsSettled(int at) => !near.AsSpan(at, Math.Min(SettledFor, near.Length - at)).Contains(false);
}
