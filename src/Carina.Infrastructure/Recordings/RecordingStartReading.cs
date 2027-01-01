using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Collection;

using Puppis.Contracts;

namespace Carina.Infrastructure.Recordings;

public static class RecordingStartReading
{
    public static RecordingStartFailure? Of(DriverProblem? problem)
    {
        if (SessionRefusalReading.TuneFailureIn(problem) is { } tuneFailure)
        {
            return RecordingStartFailure.TheTunerWouldNotTune(tuneFailure);
        }

        return problem?.Title is SessionRefusalTitles.NoDeviceFree or SessionRefusalTitles.DeviceBusy
            ? RecordingStartFailure.NoTunerWasFree
            : null;
    }

    public static DiskPassedOver? DiskThatWouldNotTakeIt(DriverProblem? problem)
        => problem?.Title switch
        {
            SessionRefusalTitles.UnknownOutputRoot => DiskPassedOver.NotFound,
            SessionRefusalTitles.OutputUnavailable => DiskPassedOver.NotWritable,
            _ => null,
        };
}
