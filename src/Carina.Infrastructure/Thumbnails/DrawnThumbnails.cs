using Carina.Domain.Recordings;
using Carina.Domain.Thumbnails;
using Carina.Infrastructure.Encodings;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Thumbnails;

public sealed class DrawnThumbnails(
    IRecordingDirectory recordings,
    ThumbnailSettings settings,
    TroublesToldLately lately,
    ILogger<DrawnThumbnails> logger) : IDrawnThumbnails
{
    private const string Unread = "thumbnail:unread";

    public async Task<DrawnThumbnail> OfAsync(RecordingId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (await recordings.FindAsync(id, cancellationToken) is not { } recording)
        {
            return DrawnThumbnail.Refused(DrawnThumbnailRefusal.NoSuchRecording, ThumbnailState.Pending);
        }

        if (recording.ThumbnailState is not ThumbnailState.Ready)
        {
            return DrawnThumbnail.Refused(DrawnThumbnailRefusal.NoPictureWasDrawn, recording.ThumbnailState);
        }

        if (!settings.DrawsAnything)
        {
            return DrawnThumbnail.Refused(DrawnThumbnailRefusal.PictureOutOfReach, recording.ThumbnailState);
        }

        try
        {
            byte[] read = await File.ReadAllBytesAsync(
                System.IO.Path.Combine(settings.WrittenTo!, id.Wire + ThumbnailJob.Extension),
                cancellationToken);

            lately.Cleared(Unread, id.Value);

            return read.Length > 0
                ? DrawnThumbnail.Of(read)
                : DrawnThumbnail.Refused(DrawnThumbnailRefusal.PictureOutOfReach, recording.ThumbnailState);
        }
        catch (Exception gone) when (gone is FileNotFoundException or DirectoryNotFoundException)
        {
            return DrawnThumbnail.Refused(DrawnThumbnailRefusal.PictureOutOfReach, recording.ThumbnailState);
        }
        catch (Exception unread) when (unread is IOException or UnauthorizedAccessException)
        {
            logger.Log(
                lately.IsNews(Unread, id.Value, unread.GetType().Name) ? LogLevel.Warning : LogLevel.Debug,
                unread,
                "The picture of recording {Recording} could not be read.",
                id.Wire);

            return DrawnThumbnail.Refused(DrawnThumbnailRefusal.PictureOutOfReach, recording.ThumbnailState);
        }
    }
}
