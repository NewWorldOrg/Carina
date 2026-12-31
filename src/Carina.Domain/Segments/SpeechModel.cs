namespace Carina.Domain.Segments;

public sealed class SpeechModel
{
    public SpeechModel(SpeechModelId id, string name, IReadOnlyList<SpeechModelFile> files, bool runsHere)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(files);

        if (files.Count is 0)
        {
            throw new ArgumentException("A speech model is made of at least one file.", nameof(files));
        }

        Id = id;
        Name = HeardWords.Named(name);
        Files = files;
        RunsHere = runsHere;
    }

    public SpeechModelId Id { get; }

    public string Name { get; }

    public IReadOnlyList<SpeechModelFile> Files { get; }

    public bool RunsHere { get; }

    public long Bytes => Files.Sum(file => file.Bytes);
}
