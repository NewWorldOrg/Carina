namespace Carina.Domain.Segments;

public readonly record struct SponsorLettersPlace(int X, int Y, int Size, int Gap, float Likeness)
{
    public const int SameWithin = 3;

    public double CentreX => X + (LetterEdges.SideOf(Size) / 2.0);

    public double CentreY => Y + (LetterEdges.SideOf(Size) / 2.0);

    public bool IsAt(SponsorLettersPlace other, double within = SameWithin)
        => Math.Abs(CentreX - other.CentreX) <= within && Math.Abs(CentreY - other.CentreY) <= within;

    public bool IsTheSameAs(SponsorLettersPlace other) => IsAt(other) && Math.Abs(Gap - other.Gap) <= SameWithin;
}
