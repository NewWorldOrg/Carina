namespace Carina.Infrastructure.Streaming;

public static class FfmpegComplaints
{
    public const string NoStream = "matches no streams";

    public const string InTheCaptionFilter = "in filtergraph description";

    public static bool RefusedForWantOfACaptionStream(string note)
    {
        ArgumentNullException.ThrowIfNull(note);

        return note
            .Split('\n')
            .Any(line => line.Contains(InTheCaptionFilter, StringComparison.Ordinal) && line.Contains(NoStream, StringComparison.Ordinal));
    }

    public static bool RefusedForWantOfAStream(string note)
    {
        ArgumentNullException.ThrowIfNull(note);

        return note.Contains(NoStream, StringComparison.Ordinal);
    }
}
