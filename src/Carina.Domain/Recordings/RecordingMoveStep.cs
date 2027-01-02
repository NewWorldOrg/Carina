namespace Carina.Domain.Recordings;

public enum RecordingMoveStep
{
    Waiting = 1,

    Copying = 2,

    Switched = 3,

    Done = 4,

    Failed = 5,
}

public static class RecordingMoveSteps
{
    private static readonly IReadOnlyDictionary<RecordingMoveStep, string> ByStep = new Dictionary<RecordingMoveStep, string>
    {
        [RecordingMoveStep.Waiting] = "waiting",
        [RecordingMoveStep.Copying] = "copying",
        [RecordingMoveStep.Switched] = "switched",
        [RecordingMoveStep.Done] = "done",
        [RecordingMoveStep.Failed] = "failed",
    };

    public static IReadOnlyList<string> Words { get; } = [.. ByStep.Values];

    public static string Word(RecordingMoveStep step)
        => ByStep.TryGetValue(step, out string? word)
            ? word
            : throw new ArgumentOutOfRangeException(nameof(step), step, "A move is at one of the steps the table names.");

    public static RecordingMoveStep Read(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        foreach ((RecordingMoveStep step, string written) in ByStep)
        {
            if (string.Equals(written, word, StringComparison.Ordinal))
            {
                return step;
            }
        }

        throw new ArgumentException($"'{word}' is not a step a move of a recording is ever at.", nameof(word));
    }
}
