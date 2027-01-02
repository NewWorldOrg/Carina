using Carina.Domain.Playback;
using Carina.Domain.Recordings;
using Carina.Domain.Streaming;

namespace Carina.Api.Tests.Feature.Playback;

internal sealed class GatedPlaybackFiles(byte[] bytes) : IPlaybackFileStore
{
    public GatedStream Handed { get; } = new(bytes);

    public PlaybackFileSearch Find(OutputRoot root, RecordingFileName fileName)
        => PlaybackFileSearch.Of(new PlaybackFile(root, fileName, bytes.Length));

    public Task<PlaybackFileSearch> FindAsync(OutputRoot root, RecordingFileName fileName, CancellationToken cancellationToken)
        => Task.FromResult(Find(root, fileName));

    public PlaybackFileOpening OpenRead(PlaybackFile file) => PlaybackFileOpening.Of(Handed);

    public StreamSource? SourceOf(PlaybackFile file) => null;
}
