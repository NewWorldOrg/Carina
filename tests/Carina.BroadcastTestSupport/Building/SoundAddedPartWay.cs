using Carina.Broadcast.Descriptors;
using Carina.Broadcast.Sections;
using Carina.Broadcast.Tables;

namespace Carina.BroadcastTestSupport;

public static class SoundAddedPartWay
{
    public const int AdtsSound = 0x0F;

    public const int VersionBefore = 0;

    public const int VersionAfter = 1;

    public static byte[] Into(byte[] stream, int programNumber, int mapPid, TimeSpan joinsAfter, bool carriesTheSound = true)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfLessThan(joinsAfter, TimeSpan.Zero);

        ProgramMapTable written = CarouselSplice.FirstMap(stream, mapPid);
        int added = AddedPid(written);
        byte[] before = Map(written, programNumber, VersionBefore, carried => carried.Pid != added);
        byte[] after = Map(written, programNumber, VersionAfter, _ => true);
        long ticks = joinsAfter.Ticks * TransportStreamWriter.ProgrammeClockTicksPerSecond / TimeSpan.TicksPerSecond;
        TransportStreamWriter maps = new(mapPid);
        List<byte> spliced = [];
        long? first = null;
        bool joined = false;

        for (int at = 0; at + TransportStreamWriter.PacketSize <= stream.Length; at += TransportStreamWriter.PacketSize)
        {
            byte[] packet = stream[at..(at + TransportStreamWriter.PacketSize)];

            if (!TransportPacket.TryRead(packet, out TransportPacket read))
            {
                spliced.AddRange(packet);
            }
            else if (read.Pid == added)
            {
                joined = joined || Reached(read, ticks, ref first);

                if (joined && carriesTheSound)
                {
                    spliced.AddRange(packet);
                }
            }
            else if (read.Pid != mapPid)
            {
                spliced.AddRange(packet);
            }
            else if (read.PayloadUnitStart)
            {
                spliced.AddRange(Written(maps, joined ? after : before));
            }
        }

        return [.. spliced];
    }

    public static int AddedPid(byte[] stream, int mapPid)
    {
        ArgumentNullException.ThrowIfNull(stream);

        return AddedPid(CarouselSplice.FirstMap(stream, mapPid));
    }

    private static int AddedPid(ProgramMapTable written)
        => written.Streams.Where(carried => carried.StreamType is AdtsSound).Skip(1).First().Pid;

    private static bool Reached(TransportPacket read, long ticks, ref long? first)
    {
        if (!read.PayloadUnitStart)
        {
            return false;
        }

        long pts = PesWriter.TimestampOf(read.Payload);
        first ??= pts;

        return pts - first.Value >= ticks;
    }

    private static byte[] Map(ProgramMapTable written, int programNumber, int version, Func<ElementaryStream, bool> kept)
        => new PmtWriter
        {
            ProgramNumber = programNumber,
            PcrPid = written.PcrPid ?? PmtWriter.NoPcr,
            VersionNumber = version,
            Descriptors = Loop(written.Descriptors),
            Streams = [.. written.Streams.Where(kept).Select(carried => PmtWriter.Stream(carried.StreamType, carried.Pid, Loop(carried.Descriptors)))],
        }.ToBytes();

    private static byte[] Loop(IReadOnlyList<Descriptor> descriptors)
        => DescriptorWriter.Loop([.. descriptors.Select(descriptor => DescriptorWriter.Of(descriptor.Tag, descriptor.Payload.ToArray()))]);

    private static IEnumerable<byte> Written(TransportStreamWriter writer, byte[] section)
    {
        int before = writer.Packets.Count;

        writer.Sections(section);

        return writer.Packets.Skip(before).SelectMany(packet => packet);
    }
}
