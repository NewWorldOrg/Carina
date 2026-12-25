namespace Carina.Domain.Segments;

public sealed record FilmInBoth(TimeSpan Starts, TimeSpan Ends, TimeSpan Later, int Alike, int Worth)
{
    public TimeSpan Length => Ends - Starts;

    public bool IsMostly(FilmInBoth other)
    {
        ArgumentNullException.ThrowIfNull(other);

        TimeSpan shared = SharedWith(other);

        return shared * 2 >= Length && shared * 2 >= other.Length;
    }

    public bool IsApartFrom(FilmInBoth other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return SharedWith(other) <= TimeSpan.Zero && (Later - other.Later).Duration() >= FilmsInBoth.OneLaterWithin;
    }

    private TimeSpan SharedWith(FilmInBoth other) => (Ends < other.Ends ? Ends : other.Ends) - (Starts > other.Starts ? Starts : other.Starts);
}

public static class FilmsInBoth
{
    public const int FewestWindows = 3;

    public const int MostFilms = 10;

    public const int FewestSecondsAlike = 10;

    public const int LaterStepsEachWay = 12;

    public static readonly TimeSpan WindowsApart = TimeSpan.FromSeconds(2);

    public static readonly TimeSpan LaterStep = TimeSpan.FromSeconds(1d / 60);

    public static readonly TimeSpan OneLaterWithin = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan BesideAnAdvert = TimeSpan.FromSeconds(0.3);

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private static readonly int StepsInAWindow = (int)(FilmLight.Window / Step);

    private static readonly int StepsApart = (int)(WindowsApart / Step);

    public static TimeSpan Step => StoryFilms.Step;

    public static IReadOnlyList<FilmInBoth> Find(FilmTrack here, FilmTrack there, IReadOnlyList<AdvertStretch> adverts)
    {
        ArgumentNullException.ThrowIfNull(here);
        ArgumentNullException.ThrowIfNull(there);
        ArgumentNullException.ThrowIfNull(adverts);

        return
        [
            .. Roughly(here, there, adverts)
                .SelectMany(rough => Measured(here, there, rough, adverts))
                .Where(film => film.Alike >= FewestSecondsAlike)
                .OrderByDescending(film => film.Worth),
        ];
    }

    private static List<RoughFilm> Roughly(FilmTrack here, FilmTrack there, IReadOnlyList<AdvertStretch> adverts)
    {
        FilmWindows windows = new(here.Sampled(Step), StepsInAWindow, StepsApart);
        FilmWindows places = new(there.Sampled(Step), StepsInAWindow, 1);
        bool[] told = [.. Enumerable.Range(0, windows.Count).Select(window => !Holds(adverts, StartOf(window), StartOf(window) + FilmLight.Window))];
        int[] worths = new int[windows.Count];
        List<RoughFilm> found = [];

        for (int shift = -StepsApart * (windows.Count - 1); shift < places.Count; shift++)
        {
            int first = Math.Max(0, (StepsApart - 1 - shift) / StepsApart);
            int end = Math.Min(windows.Count, (places.Count - 1 - shift) / StepsApart + 1);

            for (int window = first; window < end; window++)
            {
                worths[window] = told[window] ? WorthOf(windows.Beside(window, places, shift + (window * StepsApart))) : -1;
            }

            BestStretch alike = BestStretch.Of(worths.AsSpan(first, Math.Max(0, end - first)));

            if (alike.Worth >= FewestWindows)
            {
                found.Add(new RoughFilm(StartOf(first + alike.First), StartOf(first + alike.End - 1) + FilmLight.Window, there.From - here.From + (Step * shift), alike.Worth));
            }
        }

        return Apart(found);

        TimeSpan StartOf(int window) => here.From + (WindowsApart * window);
    }

    private static int WorthOf(FilmLikeness likeness) => likeness switch
    {
        FilmLikeness.Alike => 1,
        FilmLikeness.Unlike => -1,
        _ => 0,
    };

    private static List<RoughFilm> Apart(IEnumerable<RoughFilm> found)
    {
        List<RoughFilm> kept = [];

        foreach (RoughFilm film in found.OrderByDescending(film => film.Worth).TakeWhile(_ => kept.Count < MostFilms).Where(film => !kept.Exists(film.IsTheSameAs)))
        {
            kept.Add(film);
        }

        return kept;
    }

    private static FilmInBoth[] Measured(FilmTrack here, FilmTrack there, RoughFilm rough, IReadOnlyList<AdvertStretch> adverts)
        => Enumerable.Range(-LaterStepsEachWay, (2 * LaterStepsEachWay) + 1)
            .OrderBy(Math.Abs)
            .Select(step => MeasuredAt(here, there, rough with { Later = rough.Later + (LaterStep * step) }, adverts))
            .MaxBy(films => films.Select(film => (film.Worth, film.Alike)).DefaultIfEmpty().Max())!;

    private static FilmInBoth[] MeasuredAt(FilmTrack here, FilmTrack there, RoughFilm rough, IReadOnlyList<AdvertStretch> adverts)
    {
        TimeSpan from = here.From > there.From - rough.Later ? here.From : there.From - rough.Later;
        TimeSpan to = here.To < there.To - rough.Later ? here.To : there.To - rough.Later;
        int samples = Math.Max(0, (int)((to - from) / Second)) * FilmSeconds.InASecond;
        float[] one = here.Sampled(from, FilmSeconds.Step, samples);
        float[] other = there.Sampled(from + rough.Later, FilmSeconds.Step, samples);
        int first = Math.Clamp((int)((rough.Starts - from) / FilmSeconds.Step), 0, samples);
        int end = Math.Clamp((int)((rough.Ends - from) / FilmSeconds.Step), first, samples);
        HashSet<int> cutElsewhere = [.. there.CutsSampled(from + rough.Later, FilmSeconds.Step)];
        int[] cuts = [.. here.CutsSampled(from, FilmSeconds.Step).Where(IsCutInBoth)];

        FilmSeconds seconds = FilmSeconds.Of(one, other, cuts, UsualDifference(one.AsSpan(first..end), other.AsSpan(first..end)), IsAnAdvert);

        return [.. seconds.Films().Select(film => new FilmInBoth(from + (FilmSeconds.Step * film.First), from + (FilmSeconds.Step * film.End), rough.Later, film.Alike, film.Worth))];

        bool IsAnAdvert(int second) => Holds(adverts, from + (Second * second) + BesideAnAdvert, from + (Second * (second + 1)) - BesideAnAdvert);

        bool IsCutInBoth(int cut) => Enumerable.Range(cut - 1, 3).Any(cutElsewhere.Contains) && !IsInsideAnAdvert(from + (FilmSeconds.Step * cut));

        bool IsInsideAnAdvert(TimeSpan at) => adverts.Any(advert => at > advert.Starts + BesideAnAdvert && at < advert.Ends - BesideAnAdvert);
    }

    private static float UsualDifference(ReadOnlySpan<float> here, ReadOnlySpan<float> there)
    {
        float[] differences = new float[here.Length];

        for (int at = 0; at < here.Length; at++)
        {
            differences[at] = there[at] - here[at];
        }

        Array.Sort(differences);

        return differences.Length is 0 ? 0 : differences[differences.Length / 2];
    }

    private static bool Holds(IReadOnlyList<AdvertStretch> adverts, TimeSpan from, TimeSpan to) => adverts.Any(advert => advert.Starts < to && advert.Ends > from);

    private readonly record struct RoughFilm(TimeSpan Starts, TimeSpan Ends, TimeSpan Later, int Worth)
    {
        public bool IsTheSameAs(RoughFilm other) => (Later - other.Later).Duration() < OneLaterWithin && Starts < other.Ends && Ends > other.Starts;
    }
}
