namespace Carina.Domain.Segments;

public sealed class SpeechModels
{
    private readonly SpeechModel standard;

    public SpeechModels(IReadOnlyList<SpeechModel> known)
    {
        ArgumentNullException.ThrowIfNull(known);

        if (known.Count is 0)
        {
            throw new ArgumentException("At least one speech model is known.", nameof(known));
        }

        if (HoldsTwice(known.Select(model => model.Id.Value))
            || HoldsTwice(known.Select(model => model.Name))
            || HoldsTwice(known.SelectMany(model => model.Files).Select(file => file.Name)))
        {
            throw new ArgumentException("No two speech models share an id, the name their words are kept under or the name of a file.", nameof(known));
        }

        Offered = [.. known.Where(model => model.RunsHere)];
        standard = Offered.Count is 0 ? known[0] : Offered[0];
    }

    public IReadOnlyList<SpeechModel> Offered { get; }

    public SpeechModel? Find(SpeechModelId id) => Offered.FirstOrDefault(model => model.Id.Equals(id));

    public SpeechModel Chosen(SpeechModelId? chosen) => chosen is null ? standard : Find(chosen) ?? standard;

    private static bool HoldsTwice(IEnumerable<string> names) => names.CountBy(name => name, StringComparer.Ordinal).Any(counted => counted.Value > 1);
}
