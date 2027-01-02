using System.Threading.Channels;

namespace Carina.Infrastructure.Segments;

public sealed class ChosenAtOnce
{
    private readonly Channel<bool> told = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public void Tell() => told.Writer.TryWrite(true);

    public bool TryTake() => told.Reader.TryRead(out _);

    public async Task WaitAsync(CancellationToken cancellationToken) => await told.Reader.WaitToReadAsync(cancellationToken);
}
