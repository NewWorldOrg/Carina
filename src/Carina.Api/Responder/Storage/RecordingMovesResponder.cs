using Carina.Api.Services;
using Carina.Domain.Recordings;

namespace Carina.Api.Responder.Storage;

public sealed record RecordingMoveTargetResponder(
    string Name,
    string? Folder,
    long FreeBytes,
    int Count,
    long Bytes,
    long ShortBytes);

public sealed record RecordingMovePlanResponder(int Asked, IReadOnlyList<RecordingMoveTargetResponder> Targets)
{
    public static RecordingMovePlanResponder Of(RecordingMovesPlanned planned)
    {
        ArgumentNullException.ThrowIfNull(planned);

        return new RecordingMovePlanResponder(
            planned.Plan.Asked,
            [
                .. planned.Plan.Targets.Select(line => new RecordingMoveTargetResponder(
                    line.Disk.Value,
                    planned.Folders.GetValueOrDefault(line.Disk),
                    line.FreeBytes,
                    line.Count,
                    line.Bytes,
                    line.ShortBytes)),
            ]);
    }
}

public sealed record RecordingMovesAskedResponder(string To, int Total, int AlreadyThere)
{
    public static RecordingMovesAskedResponder Of(MoveAsked asked)
    {
        ArgumentNullException.ThrowIfNull(asked);

        return new RecordingMovesAskedResponder(asked.To.Value, asked.Total, asked.AlreadyThere);
    }
}

public sealed record RecordingMovesStoppedResponder(string? From, int Stopped)
{
    public static RecordingMovesStoppedResponder Of(RecordingMovesStopped stopped)
    {
        ArgumentNullException.ThrowIfNull(stopped);

        return new RecordingMovesStoppedResponder(stopped.From?.Value, stopped.Stopped);
    }
}

public sealed record RecordingMovesForgottenResponder(string? From, int Forgotten)
{
    public static RecordingMovesForgottenResponder Of(RecordingMovesForgotten forgotten)
    {
        ArgumentNullException.ThrowIfNull(forgotten);

        return new RecordingMovesForgottenResponder(forgotten.From?.Value, forgotten.Forgotten);
    }
}
