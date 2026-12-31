using System.Buffers.Binary;
using System.Text;

using Carina.Domain.Streaming;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

internal sealed record Fragments(
    int Both,
    int PictureAlone,
    int SoundAlone,
    int Neither,
    bool TheLastCarriedBoth,
    double SecondsApart,
    ulong? FirstPicture,
    ulong? FirstSound)
{
    private const string Picture = "vide";

    private const string Sound = "soun";

    public int Counted => Both + PictureAlone + SoundAlone + Neither;

    public bool TheOnlyOneApartIsTheLast => Both == Counted || !TheLastCarriedBoth;

    public static Fragments Of(ReadOnlySpan<byte> delivered)
    {
        Dictionary<uint, (string Kind, uint Rate)> tracks = [];
        List<double> pictures = [];
        ulong? firstPicture = null;
        ulong? firstSound = null;
        int both = 0;
        int pictureAlone = 0;
        int soundAlone = 0;
        int neither = 0;
        bool lastCarriedBoth = false;

        foreach ((string name, Range body) in Boxes(delivered))
        {
            if (name is "moov")
            {
                Learn(delivered[body], tracks);

                continue;
            }

            if (name is not "moof")
            {
                continue;
            }

            HashSet<string> carried = [];

            foreach ((string inside, Range traf) in Boxes(delivered[body]))
            {
                if (inside is not "traf"
                    || Stamp(delivered[body][traf]) is not { } stamped
                    || !tracks.TryGetValue(stamped.Track, out (string Kind, uint Rate) track))
                {
                    continue;
                }

                carried.Add(track.Kind);

                if (track.Kind is Picture)
                {
                    pictures.Add((double)stamped.DecodedAt / track.Rate);
                    firstPicture ??= LivePts.Rescaled(stamped.DecodedAt, track.Rate).Value;
                }

                if (track.Kind is Sound)
                {
                    firstSound ??= LivePts.Rescaled(stamped.DecodedAt, track.Rate).Value;
                }
            }

            bool picture = carried.Contains(Picture);
            bool sound = carried.Contains(Sound);

            both += picture && sound ? 1 : 0;
            pictureAlone += picture && !sound ? 1 : 0;
            soundAlone += sound && !picture ? 1 : 0;
            neither += !picture && !sound ? 1 : 0;
            lastCarriedBoth = picture && sound;
        }

        return new Fragments(
            both,
            pictureAlone,
            soundAlone,
            neither,
            lastCarriedBoth,
            pictures.Count > 1 ? (pictures[^1] - pictures[0]) / (pictures.Count - 1) : double.PositiveInfinity,
            firstPicture,
            firstSound);
    }

    private static void Learn(ReadOnlySpan<byte> moov, Dictionary<uint, (string Kind, uint Rate)> tracks)
    {
        foreach ((string name, Range body) in Boxes(moov))
        {
            if (name is not "trak")
            {
                continue;
            }

            ReadOnlySpan<byte> trak = moov[body];
            uint? id = null;
            uint? rate = null;
            string? kind = null;

            foreach ((string inside, Range held) in Boxes(trak))
            {
                if (inside is "tkhd")
                {
                    ReadOnlySpan<byte> tkhd = trak[held];

                    id = BinaryPrimitives.ReadUInt32BigEndian(tkhd[(tkhd[0] is 1 ? 20 : 12)..]);
                }

                if (inside is "mdia")
                {
                    (string? saidKind, uint? saidRate) = Media(trak[held]);
                    kind = saidKind ?? kind;
                    rate = saidRate ?? rate;
                }
            }

            if (id is { } track && rate is { } ticks && ticks > 0 && kind is not null)
            {
                tracks[track] = (kind, ticks);
            }
        }
    }

    private static (string? Kind, uint? Rate) Media(ReadOnlySpan<byte> mdia)
    {
        string? kind = null;
        uint? rate = null;

        foreach ((string within, Range said) in Boxes(mdia))
        {
            ReadOnlySpan<byte> box = mdia[said];

            if (within is "hdlr")
            {
                kind = Encoding.ASCII.GetString(box.Slice(8, 4));
            }

            if (within is "mdhd")
            {
                rate = BinaryPrimitives.ReadUInt32BigEndian(box[(box[0] is 1 ? 20 : 12)..]);
            }
        }

        return (kind, rate);
    }

    private static (uint Track, ulong DecodedAt)? Stamp(ReadOnlySpan<byte> traf)
    {
        uint? track = null;
        ulong? decodedAt = null;

        foreach ((string name, Range body) in Boxes(traf))
        {
            ReadOnlySpan<byte> box = traf[body];

            if (name is "tfhd")
            {
                track = BinaryPrimitives.ReadUInt32BigEndian(box[4..]);
            }

            if (name is "tfdt")
            {
                decodedAt = box[0] is 1
                    ? BinaryPrimitives.ReadUInt64BigEndian(box[4..])
                    : BinaryPrimitives.ReadUInt32BigEndian(box[4..]);
            }
        }

        return track is { } id && decodedAt is { } at ? (id, at) : null;
    }

    private static List<(string Name, Range Body)> Boxes(ReadOnlySpan<byte> held)
    {
        List<(string, Range)> found = [];
        int at = 0;

        while (at + 8 <= held.Length)
        {
            long length = BinaryPrimitives.ReadUInt32BigEndian(held[at..]);
            int header = 8;

            if (length is 1)
            {
                length = (long)BinaryPrimitives.ReadUInt64BigEndian(held[(at + 8)..]);
                header = 16;
            }

            if (length < header || at + length > held.Length)
            {
                break;
            }

            found.Add((Encoding.ASCII.GetString(held.Slice(at + 4, 4)), (at + header)..(at + (int)length)));
            at += (int)length;
        }

        return found;
    }
}
