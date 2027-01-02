using Carina.Domain.Segments;

namespace Carina.Infrastructure.Segments;

public sealed record SpeechModelPutOff(SpeechModelSetback Setback, DateTimeOffset Until);

public sealed class SpeechModelDownload(SpeechModel model)
{
    private readonly TaskCompletionSource calledOff = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SpeechModel Model { get; } = model;

    public Task CalledOff => calledOff.Task;

    public bool IsCalledOff => calledOff.Task.IsCompleted;

    internal bool IsInPlace { get; private set; }

    internal bool IsGoing => !IsCalledOff && !IsInPlace;

    internal void CallOff() => calledOff.TrySetResult();

    internal void ComeIntoPlace() => IsInPlace = true;
}
