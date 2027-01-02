using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Integrity;

namespace Carina.Infrastructure.Recordings;

public static class PlacesOfThisProcess
{
    public static ReservedDiskNames Names(IntegritySettings recordings, RecordingSettings recording, EncodeSettings encodes)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(encodes);

        return new ReservedDiskNames(
            [.. recordings.OutputRoots.Select(root => root.Root), recording.OutputRoot],
            [
                .. encodes.OutputRoots.Select(root => root.Root),
                LocalWrittenFileSurvey.ThumbnailPlace,
                LocalWrittenFileSurvey.CaptionPlace,
            ]);
    }
}
