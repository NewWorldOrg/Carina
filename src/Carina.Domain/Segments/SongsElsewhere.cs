namespace Carina.Domain.Segments;

public static class SongsElsewhere
{
    public const int FramesApart = 6;

    public static IReadOnlyList<EpisodeShowing> Of(SegmentEvidence evidence, ThemePlace song, IReadOnlyList<OtherEpisode> others)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(song);
        ArgumentNullException.ThrowIfNull(others);

        return
        [
            .. others
                .Select(other => LaterIn(evidence, song, other) is { } later ? new EpisodeShowing(other, new FilmInBoth(song.Starts, song.Ends, later, 0, 0)) : null)
                .OfType<EpisodeShowing>()
                .Where(showing => EpisodeVoice.IsTheSameSound(evidence, song, showing) && !StoryFilms.AreOne(evidence.Frames, showing.Episode.Frames.Span)),
        ];
    }

    private static TimeSpan? LaterIn(SegmentEvidence evidence, ThemePlace song, OtherEpisode other)
    {
        ReadOnlySpan<uint> there = other.Fingerprints.Span;
        int first = SegmentMatcher.FrameAt(song.Starts);
        int length = SegmentMatcher.FrameAt(song.Ends) - first;

        if (first + length > evidence.Fingerprints.Length)
        {
            return null;
        }

        ReadOnlySpan<uint> here = evidence.Fingerprints.Slice(first, length);
        (TimeSpan from, TimeSpan to) = other.Programme.PartFor(song.Kind, song.Ends - song.Starts);
        int last = Math.Min(SegmentMatcher.FrameAt(to), there.Length) - length;
        int nearest = -1;
        int least = int.MaxValue;

        for (int at = Math.Max(0, SegmentMatcher.FrameAt(from)); at <= last; at++)
        {
            int unlike = Unlike(here, there.Slice(at, length));

            if (unlike < least)
            {
                (nearest, least) = (at, unlike);
            }
        }

        return nearest < 0 ? null : SegmentMatcher.Frame * (nearest - first);
    }

    private static int Unlike(ReadOnlySpan<uint> here, ReadOnlySpan<uint> there)
    {
        int unlike = 0;

        for (int frame = 0; frame < here.Length; frame += FramesApart)
        {
            unlike += SoundFingerprint.Disagreeing(here[frame], there[frame]);
        }

        return unlike;
    }
}
