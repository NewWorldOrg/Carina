namespace Carina.Infrastructure.Streaming;

public static class FfmpegComplaints
{
    public const string NoStream = "matches no streams";

    public const string NoCaptionStream = NoStream;

    public static bool RefusedForWantOfACaptionStream(string note)
    {
        ArgumentNullException.ThrowIfNull(note);

        return note.Contains(NoCaptionStream, StringComparison.Ordinal);
    }

    public static bool RefusedForWantOfAStream(string note)
    {
        ArgumentNullException.ThrowIfNull(note);

        return note.Contains(NoStream, StringComparison.Ordinal);
    }
}
