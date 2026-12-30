using Carina.Broadcast.Sections;

namespace Carina.BroadcastTestSupport;

public static class StrayClock
{
    public const int ProgramNumber = SyntheticBroadcast.SomeProgramNumber + 8;

    public const int MapPid = 0x1FB8;

    public const int SoundPid = 0x1F2;

    private const int LongerThanItIs = 0x7000;

    private const int LengthAt = 4;

    private static readonly byte[] SoundBegins = [0x00, 0x00, 0x01, PesWriter.FirstAudioStream];

    public static byte[] AtTheHeadOf(byte[] stream, int programNumber, int mapPid, TimeSpan earlier)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfLessThan(earlier, TimeSpan.Zero);

        byte[] sound = FirstSound(stream);
        byte[] heard = sound[(PesWriter.HeaderLength + sound[PesWriter.HeaderLength - 1])..];
        TransportStreamWriter programmes = new(PatWriter.Pid);
        TransportStreamWriter sounds = new(SoundPid);
        byte[] listed = PatWriter.Section(SyntheticBroadcast.SideTransportStreamId, (programNumber, mapPid), (ProgramNumber, MapPid));
        List<byte> carried = [];

        for (int at = 0; at + TransportStreamWriter.PacketSize <= stream.Length; at += TransportStreamWriter.PacketSize)
        {
            byte[] packet = stream[at..(at + TransportStreamWriter.PacketSize)];
            bool read = TransportPacket.TryRead(packet, out TransportPacket told);

            if (read && BeginsASound(told))
            {
                carried.AddRange(Beside(sounds, heard, PesWriter.TimestampOf(told.Payload), Ticks(earlier)));
            }

            carried.AddRange(read && told.Pid is PatWriter.Pid ? programmes.Sections(listed).Packets[^1] : packet);
        }

        return [.. carried];
    }

    private static byte[] FirstSound(byte[] stream)
    {
        List<byte> sound = [];
        int? carrying = null;

        for (int at = 0; at + TransportStreamWriter.PacketSize <= stream.Length; at += TransportStreamWriter.PacketSize)
        {
            if (!TransportPacket.TryRead(stream.AsSpan(at, TransportStreamWriter.PacketSize), out TransportPacket told))
            {
                continue;
            }

            if (carrying == told.Pid && told.PayloadUnitStart)
            {
                return [.. sound];
            }

            if (carrying is null && BeginsASound(told))
            {
                carrying = told.Pid;
            }

            if (carrying == told.Pid)
            {
                sound.AddRange(told.Payload);
            }
        }

        throw new InvalidOperationException("The stream carries no whole sound to set a stray clock ahead of.");
    }

    private static bool BeginsASound(TransportPacket told)
        => told.PayloadUnitStart
           && told.Payload.Length > PesWriter.HeaderLength + PesWriter.TimestampLength
           && told.Payload[..LengthAt].SequenceEqual(SoundBegins);

    private static IEnumerable<byte> Beside(TransportStreamWriter sounds, byte[] heard, long clock, long earlier)
    {
        int before = sounds.Packets.Count;

        if (before is 0)
        {
            byte[] stray = PesWriter.Sound(clock - earlier, heard);
            stray[LengthAt] = LongerThanItIs >> 8;
            stray[LengthAt + 1] = LongerThanItIs & 0xFF;
            PesWriter.Packets(sounds, stray);
        }

        PesWriter.Packets(sounds, PesWriter.Sound(clock, heard));

        return [.. before is 0 ? Map() : [], .. sounds.Packets.Skip(before).SelectMany(packet => packet)];
    }

    private static byte[] Map()
        => new TransportStreamWriter(MapPid)
            .Sections(new PmtWriter
            {
                ProgramNumber = ProgramNumber,
                Streams = [PmtWriter.Stream(SoundAddedPartWay.AdtsSound, SoundPid, [])],
            }.ToBytes())
            .Bytes;

    private static long Ticks(TimeSpan span) => span.Ticks * TransportStreamWriter.ProgrammeClockTicksPerSecond / TimeSpan.TicksPerSecond;
}
