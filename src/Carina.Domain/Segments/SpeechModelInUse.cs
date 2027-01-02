namespace Carina.Domain.Segments;

public enum SpeechModelFiles
{
    Missing = 0,

    Unchecked = 1,

    Checked = 2,
}

public sealed record SpeechModelInUse(SpeechModel Model, bool IsChosen)
{
    public static SpeechModelInUse? Of(SpeechModel chosen, IReadOnlyList<SpeechModel> offered, IReadOnlyDictionary<SpeechModelId, SpeechModelFiles> files)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        ArgumentNullException.ThrowIfNull(offered);
        ArgumentNullException.ThrowIfNull(files);

        return files.GetValueOrDefault(chosen.Id) switch
        {
            SpeechModelFiles.Checked => new SpeechModelInUse(chosen, true),
            SpeechModelFiles.Unchecked => null,
            _ => offered.FirstOrDefault(other => files.GetValueOrDefault(other.Id) is SpeechModelFiles.Checked) is { } other
                ? new SpeechModelInUse(other, false)
                : null,
        };
    }
}
