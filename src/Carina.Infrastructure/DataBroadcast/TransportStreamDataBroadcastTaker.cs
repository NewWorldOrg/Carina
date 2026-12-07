using System.Globalization;

using Carina.Domain.Captions;
using Carina.Domain.Channels;
using Carina.Domain.DataBroadcast;
using Carina.Domain.Streaming;

namespace Carina.Infrastructure.DataBroadcast;

public sealed class TransportStreamDataBroadcastTaker(
    IRecordingClockStart starts,
    CaptionSettings settings,
    TimeProvider clock) : IDataBroadcastTaker
{
    public const int Mouthful = 1 << 20;

    public async Task<DataBroadcastTaking> TakeAsync(string source, ServiceId service, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(source);
        ArgumentNullException.ThrowIfNull(service);

        using CancellationTokenSource deadline = new(settings.LongestTranscription, clock);
        using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        Gathered gathered;

        try
        {
            gathered = await GatherAsync(source, service, waiting.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return DataBroadcastTaking.Failed(
                DataBroadcastFault.TimedOut,
                string.Create(CultureInfo.InvariantCulture, $"it was still reading after {settings.LongestTranscription}"));
        }
        catch (IOException unreadable)
        {
            return DataBroadcastTaking.Failed(DataBroadcastFault.Unreadable, unreadable.Message);
        }

        if (gathered.Record is not { Modules: > 0 } record)
        {
            return DataBroadcastTaking.Missing() with { Dropped = gathered.Dropped };
        }

        RecordingClockStartReading reading = await starts.ReadAsync(source, cancellationToken);

        if (reading.Start is not { } begins)
        {
            return DataBroadcastTaking.Failed(DataBroadcastFault.ClockUnread, reading.Note);
        }

        long startsAt = Ticks(begins);

        return DataBroadcastTaking.Taken(
            record.Shifted(Turns(startsAt - gathered.FirstHeard), startsAt).Within(DataBroadcastRecord.MostBytes)) with
        {
            Dropped = gathered.Dropped,
        };
    }

    public static long Turns(long apart)
    {
        long turn = (long)LivePts.ComesAroundAt;

        return (long)Math.Round(apart / (double)turn, MidpointRounding.AwayFromZero) * turn;
    }

    private static async Task<Gathered> GatherAsync(string source, ServiceId service, CancellationToken cancellationToken)
    {
        CarouselReader reader = new(service);
        CarouselState state = new();
        DataBroadcastRecordBuilder builder = new();
        HashSet<DroppedCarousel> dropped = [];
        byte[] mouthful = new byte[Mouthful];

        await using FileStream reading = File.OpenRead(source);
        int read;

        while ((read = await reading.ReadAsync(mouthful, cancellationToken)) > 0)
        {
            foreach (CarouselSignalRead signal in reader.Read(mouthful.AsSpan(0, read)))
            {
                Take(builder, dropped, state.Apply(signal.Signal, signal.At), signal.At);
            }
        }

        return reader.FirstHeard is { } from
            ? new Gathered(builder.Build(from, Math.Max(from, reader.Now ?? from)), from, [.. dropped])
            : new Gathered(null, 0, [.. dropped]);
    }

    private static void Take(
        DataBroadcastRecordBuilder builder,
        HashSet<DroppedCarousel> dropped,
        IReadOnlyList<CarouselDelta> deltas,
        long at)
    {
        foreach (CarouselDelta delta in deltas)
        {
            builder.Take(delta, at);

            if (delta is CarouselDelta.CarouselDropped gone)
            {
                dropped.Add(new DroppedCarousel(gone.Tag, gone.Reason));
            }
        }
    }

    private static long Ticks(TimeSpan at)
        => (long)Math.Round((decimal)at.Ticks * StreamClock.Hertz / TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero);

    private sealed record Gathered(DataBroadcastRecord? Record, long FirstHeard, IReadOnlyList<DroppedCarousel> Dropped);
}
