using Carina.Api.Common;
using Carina.Domain.Recordings;

namespace Carina.Api.Controllers.Storage;

public static class MoveAskingText
{
    public static readonly string Description =
        "Give either from, the name of the disk whose recordings are all meant, or ids, between one and "
        + $"{MoveWish.MostAtOnce} recording ids.";

    public static bool NamesADiskNoneCanBe(string? from, IReadOnlyList<string>? ids)
        => ids is null && !string.IsNullOrWhiteSpace(from) && !OutputRoot.IsUsable(from);

    public static MoveWish? Read(string? from, IReadOnlyList<string>? ids)
    {
        if (from is not null)
        {
            return ids is null && OutputRoot.IsUsable(from) ? MoveWish.EverythingOn(new OutputRoot(from)) : null;
        }

        if (ids is not { Count: > 0 and <= MoveWish.MostAtOnce })
        {
            return null;
        }

        RecordingId[] named = [.. ids.Select(RecordingIdText.Read).OfType<RecordingId>()];

        return named.Length == ids.Count ? MoveWish.These(named) : null;
    }
}
