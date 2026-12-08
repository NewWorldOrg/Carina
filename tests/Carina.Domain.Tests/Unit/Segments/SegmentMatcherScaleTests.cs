using System.Runtime.InteropServices;

using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Xunit.Abstractions;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Scale")]
public sealed class SegmentMatcherScaleTests(ITestOutputHelper output)
{
    private const int Hours = 170;

    private const int MinutesEach = 30;

    private const int FramesEach = MinutesEach * 60 * 1000 / 16;

    private const int Recordings = Hours * 60 / MinutesEach;

    private const int AdvertFrames = 938;

    [Fact(DisplayName = "one recording matched against 170 hours of fingerprints finds every advert it shares and the one it repeats")]
    public void OneRecordingMatchedAgainst170HoursFindsWhatItShares()
    {
        uint[] archive = Random(1, Recordings * FramesEach);
        RecordedSound[] origins = [.. Enumerable.Range(0, Recordings).Select(_ => new RecordedSound(RecordingId.New()))];
        uint[] heard = Random(2, FramesEach);
        int[] shared = [17, 151, 299];

        for (int advert = 0; advert < shared.Length; advert++)
        {
            archive.AsSpan((shared[advert] * FramesEach) + 40_000, AdvertFrames).CopyTo(heard.AsSpan(10_000 + (advert * 20_000), AdvertFrames));
        }

        heard.AsSpan(10_000, AdvertFrames).CopyTo(heard.AsSpan(90_000, AdvertFrames));

        SoundTrack track = SoundTrack.Of(heard, []);
        RecordedSound itself = new(RecordingId.New());

        List<SoundMatch> matches = Matched(track, archive, origins, itself);

        output.WriteLine($"{MinutesEach} minutes matched against {Recordings} recordings, {Hours} hours: {matches.Count} matches.");

        Assert.Equal<SoundOrigin>([origins[shared[0]], itself, origins[shared[1]], origins[shared[2]], origins[shared[0]]], [.. matches.Select(match => match.Other)]);
    }

    private static List<SoundMatch> Matched(SoundTrack track, uint[] archive, RecordedSound[] origins, RecordedSound itself)
    {
        SegmentMatcher matcher = SegmentMatcher.For(track);
        List<SoundMatch> matches = [];

        for (int recording = 0; recording < origins.Length; recording++)
        {
            matches.AddRange(matcher.Against(origins[recording], archive.AsSpan(recording * FramesEach, FramesEach), []));
        }

        matches.AddRange(matcher.AgainstItself(itself));

        return [.. matches.OrderBy(match => match.Heard.Starts)];
    }

    private static uint[] Random(int seed, int frames)
    {
        Random random = new(seed);
        uint[] fingerprints = new uint[frames];

        random.NextBytes(MemoryMarshal.AsBytes(fingerprints.AsSpan()));

        return fingerprints;
    }
}
