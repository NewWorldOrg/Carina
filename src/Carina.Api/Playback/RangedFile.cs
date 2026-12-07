using System.Buffers;
using System.Globalization;

namespace Carina.Api.Playback;

public static class RangedFile
{
    public const int ChunkSize = 64 * 1024;

    public static void Refuse(HttpContext context, long size)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
        context.Response.Headers.ContentRange =
            string.Create(CultureInfo.InvariantCulture, $"{ByteRange.Unit} */{size}");
    }

    public static void Describe(HttpContext context, string mediaType, ByteRange asked, long size)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(asked);

        context.Response.ContentType = mediaType;
        context.Response.ContentLength = asked.Count;

        if (asked.Answer is not RangeAnswer.Part)
        {
            context.Response.StatusCode = StatusCodes.Status200OK;

            return;
        }

        context.Response.StatusCode = StatusCodes.Status206PartialContent;
        context.Response.Headers.ContentRange = string.Create(
            CultureInfo.InvariantCulture,
            $"{ByteRange.Unit} {asked.From}-{asked.Last}/{size}");
    }

    public static async Task<HandedOver> HandOverAsync(
        Stream reading,
        Stream writing,
        long count,
        CancellationToken stopping)
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(writing);

        byte[] buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
        bool writingNow = false;

        try
        {
            long left = count;

            while (left > 0)
            {
                int wanted = (int)Math.Min(left, buffer.Length);

                writingNow = false;

                int read = await reading.ReadAsync(buffer.AsMemory(0, wanted), stopping);

                if (read is 0)
                {
                    return new HandedOver(HandOverEnding.Short, null);
                }

                writingNow = true;

                await writing.WriteAsync(buffer.AsMemory(0, read), stopping);
                left -= read;
            }

            return new HandedOver(HandOverEnding.Whole, null);
        }
        catch (IOException) when (writingNow)
        {
            return new HandedOver(HandOverEnding.ReaderWentAway, null);
        }
        catch (IOException unread)
        {
            return new HandedOver(HandOverEnding.ReadingFailed, unread);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public enum HandOverEnding
    {
        Whole = 1,

        Short = 2,

        ReaderWentAway = 3,

        ReadingFailed = 4,
    }

    public readonly record struct HandedOver(HandOverEnding Ending, IOException? Unread)
    {
        public bool CutShort => Ending is HandOverEnding.ReaderWentAway or HandOverEnding.ReadingFailed;
    }
}
