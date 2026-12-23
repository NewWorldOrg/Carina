namespace Carina.Domain.Segments;

public readonly record struct QuietStretch(TimeSpan From, TimeSpan To)
{
    public TimeSpan Length => To - From;

    public TimeSpan Middle => From + (Length / 2);
}
