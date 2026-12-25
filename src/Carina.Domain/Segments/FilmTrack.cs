namespace Carina.Domain.Segments;

public sealed class FilmTrack
{
    private readonly PlacedFrame[] frames;

    private readonly TimeSpan[] cuts;

    private FilmTrack(PlacedFrame[] frames, TimeSpan from, TimeSpan to)
    {
        this.frames = frames;
        cuts = [.. frames.Where(frame => frame.Light.Change >= SponsorPictures.HardChange).Select(frame => frame.At)];
        From = from;
        To = to;
    }

    public TimeSpan From { get; }

    public TimeSpan To { get; }

    public static FilmTrack Of(ReadOnlySpan<PlacedFrame> frames, TimeSpan from, TimeSpan to)
    {
        if (frames.IsEmpty || to <= frames[0].At || from >= frames[^1].At || to <= from)
        {
            return new FilmTrack([], TimeSpan.Zero, TimeSpan.Zero);
        }

        TimeSpan first = from > frames[0].At ? from : frames[0].At;
        TimeSpan last = to < frames[^1].At ? to : frames[^1].At;

        return new FilmTrack(frames[(FilmLight.FirstAfter(frames, first) - 1)..FilmLight.FirstAfter(frames, last)].ToArray(), first, last);
    }

    public float[] Sampled(TimeSpan from, TimeSpan step, int samples) => FilmLight.Sampled(frames, from, step, samples);

    public float[] Sampled(TimeSpan step) => Sampled(From, step, (int)((To - From) / step));

    public int[] CutsSampled(TimeSpan from, TimeSpan step) => [.. cuts.Where(cut => cut > from).Select(cut => (int)(((cut - from).Ticks - 1) / step.Ticks) + 1)];
}
