namespace Carina.Domain.Segments;

[Flags]
public enum BoundaryCue
{
    None = 0,

    Silence = 1,

    SilentCut = 2,

    Black = 4,

    CatalogEdge = 16,

    GuideEdge = 32,

    RecordingEdge = 64,

    AdvertCut = 128,
}

public sealed record AdvertCut(TimeSpan At, TimeSpan Length)
{
    public TimeSpan Starts => At - (Length / 2);

    public TimeSpan Ends => At + (Length / 2);

    public bool StandsForLostSound { get; init; }
}

public sealed record BoundaryCandidate(
    TimeSpan At,
    TimeSpan Earliest,
    TimeSpan Latest,
    BoundaryCue Cues,
    double SilenceDepth,
    TimeSpan SilenceLength)
{
    public AdvertCut? Cut { get; init; }

    public bool IsSilentCut => Cues.HasFlag(BoundaryCue.SilentCut);

    public bool IsRecordingEdge => Cues.HasFlag(BoundaryCue.RecordingEdge);

    public int Strength => StrengthOf(Cues);

    public static int StrengthOf(BoundaryCue cues) => cues switch
    {
        _ when cues.HasFlag(BoundaryCue.RecordingEdge) => 6,
        _ when cues.HasFlag(BoundaryCue.AdvertCut) => 5,
        _ when cues.HasFlag(BoundaryCue.SilentCut) => 4,
        _ when cues.HasFlag(BoundaryCue.CatalogEdge) => 3,
        _ when (cues & (BoundaryCue.Silence | BoundaryCue.Black)) is not BoundaryCue.None => 2,
        _ => 1,
    };
}
