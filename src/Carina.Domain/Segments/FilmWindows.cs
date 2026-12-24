namespace Carina.Domain.Segments;

public sealed class FilmWindows
{
    private readonly float[] light;

    private readonly int samples;

    private readonly int apart;

    private readonly float[] means;

    private readonly float[] spreads;

    public FilmWindows(float[] light, int samples, int apart)
    {
        ArgumentNullException.ThrowIfNull(light);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(apart);

        this.light = light;
        this.samples = samples;
        this.apart = apart;
        Count = light.Length < samples ? 0 : ((light.Length - samples) / apart) + 1;
        means = [.. Enumerable.Range(0, Count).Select(window => FilmLight.Mean(At(window)))];
        spreads = [.. Enumerable.Range(0, Count).Select(window => FilmLight.Spread(At(window), means[window]))];
    }

    public int Count { get; }

    public FilmLikeness Beside(int window, FilmWindows places, int place)
    {
        ArgumentNullException.ThrowIfNull(places);

        float together = FilmLight.Moves(spreads[window], samples) && FilmLight.Moves(places.spreads[place], samples)
            ? FilmLight.Together(At(window), places.At(place)) - (means[window] * places.means[place] * samples)
            : 0;

        return FilmLight.Compared(together, spreads[window], places.spreads[place], samples);
    }

    private ReadOnlySpan<float> At(int window) => light.AsSpan(window * apart, samples);
}
