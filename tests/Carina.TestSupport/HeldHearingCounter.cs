using Carina.Domain.Segments;

namespace Carina.TestSupport;

public sealed class HeldHearingCounter : IHearingCounter
{
    public HearingCounts Counts { get; set; } = HearingCounts.None;

    public List<string> CountedWith { get; } = [];

    public Task<HearingCounts> CountAsync(SpeechModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        CountedWith.Add(model.Id.Value);

        return Task.FromResult(Counts);
    }
}
