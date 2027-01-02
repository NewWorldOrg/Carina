using Carina.Domain.Encodings;
using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Encodings;

public sealed class EncodePlaces(IOutputRootMounts mounts, EncodeSettings settings)
{
    public bool WorksBesideTheArtefact => settings.WorkedIn is null;

    public RecordingReads Reads => mounts.Reads;

    public IReadOnlyList<OutputRoot> Held => [.. settings.OutputRoots.Select(held => held.Root)];

    public string? WhereTheRecordingIs(OutputRoot root)
    {
        ArgumentNullException.ThrowIfNull(root);

        return mounts.WhereIs(root);
    }

    public string? WhereTheArtefactGoes(OutputRoot root)
    {
        ArgumentNullException.ThrowIfNull(root);

        return settings.OutputRoots.FirstOrDefault(held => held.Root.Equals(root))?.Path;
    }

    public string? WhereTheWorkGoes(OutputRoot root) => settings.WorkedIn ?? WhereTheArtefactGoes(root);
}
