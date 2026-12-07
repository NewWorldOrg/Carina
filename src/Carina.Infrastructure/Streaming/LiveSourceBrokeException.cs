namespace Carina.Infrastructure.Streaming;

public sealed class LiveSourceBrokeException(LiveFragmentFault fault)
    : Exception($"What was being sent live broke: {fault}.")
{
    public LiveFragmentFault Fault { get; } = fault;
}
