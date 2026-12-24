namespace Carina.Domain.Segments;

public static class StoryFilms
{
    public const double LeastCompared = 0.8;

    public const double LeastAlike = 0.8;

    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan Step = TimeSpan.FromSeconds(0.2);

    private static readonly int StepsInAWindow = (int)(FilmLight.Window / Step);

    public static bool AreOne(ReadOnlySpan<PlacedFrame> one, ReadOnlySpan<PlacedFrame> other)
    {
        float[] here = Sampled(one);
        float[] there = Sampled(other);
        int stretch = Math.Min((int)(Longest / FilmLight.Window), Math.Min(here.Length, there.Length) / StepsInAWindow);

        if (stretch is 0)
        {
            return false;
        }

        FilmWindows windows = new(here, StepsInAWindow, StepsInAWindow);
        FilmWindows places = new(there, StepsInAWindow, 1);

        for (int shift = StepsInAWindow - here.Length; shift <= there.Length - StepsInAWindow; shift++)
        {
            if (IsAStretchAlike(windows, places, shift, stretch))
            {
                return true;
            }
        }

        return false;
    }

    private static float[] Sampled(ReadOnlySpan<PlacedFrame> frames)
        => frames.IsEmpty ? [] : FilmLight.Sampled(frames, TimeSpan.Zero, Step, (int)(frames[^1].At / Step));

    private static bool IsAStretchAlike(FilmWindows windows, FilmWindows places, int shift, int stretch)
    {
        Span<FilmLikeness> last = stackalloc FilmLikeness[stretch];
        int compared = 0;
        int alike = 0;
        int first = Math.Max(0, (int)Math.Ceiling(-shift / (double)StepsInAWindow));

        last.Clear();

        for (int window = first; window < windows.Count && (window * StepsInAWindow) + shift < places.Count; window++)
        {
            FilmLikeness found = windows.Beside(window, places, (window * StepsInAWindow) + shift);
            ref FilmLikeness oldest = ref last[window % stretch];

            compared += Counts(found is not FilmLikeness.Untold) - Counts(oldest is not FilmLikeness.Untold);
            alike += Counts(found is FilmLikeness.Alike) - Counts(oldest is FilmLikeness.Alike);
            oldest = found;

            if (compared >= stretch * LeastCompared && alike >= compared * LeastAlike)
            {
                return true;
            }
        }

        return false;
    }

    private static int Counts(bool counts) => counts ? 1 : 0;
}
