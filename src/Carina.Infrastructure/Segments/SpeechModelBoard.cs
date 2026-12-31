using Carina.Domain.Segments;

namespace Carina.Infrastructure.Segments;

public sealed class SpeechModelBoard(SpeechModels models, SpeechModelFolder folder, ChosenAtOnce told) : ISpeechModelStandings
{
    private readonly Lock gate = new();

    private SpeechModel? chosen;

    private long? received;

    private SpeechModelSetback? setback;

    public SpeechModelInUse? InUse
    {
        get
        {
            SpeechModel? now;

            lock (gate)
            {
                now = chosen;
            }

            return now is null ? null : SpeechModelInUse.Of(now, models.Offered, models.Offered.ToDictionary(model => model.Id, folder.StandingOf));
        }
    }

    public IReadOnlyList<SpeechModelStanding> Read()
    {
        SpeechModelId? inUse = InUse?.Model.Id;

        lock (gate)
        {
            return [.. models.Offered.Select(model => model.Id.Equals(inUse) ? new SpeechModelStanding(model, SpeechModelState.InUse) : NotInUse(model))];
        }
    }

    public void LookAgain()
    {
        lock (gate)
        {
            setback = null;
        }

        told.Tell();
    }

    public bool Choose(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        lock (gate)
        {
            if (model.Id.Equals(chosen?.Id))
            {
                return false;
            }

            chosen = model;
            received = null;
            setback = null;

            return true;
        }
    }

    public void Receive(long bytes)
    {
        lock (gate)
        {
            received = bytes;
            setback = null;
        }
    }

    public void End(SpeechModelSetback? withSetback = null)
    {
        lock (gate)
        {
            received = null;
            setback = withSetback;
        }
    }

    private SpeechModelStanding NotInUse(SpeechModel model)
    {
        if (!model.Id.Equals(chosen?.Id))
        {
            return new SpeechModelStanding(model, SpeechModelState.Idle);
        }

        if (received is not null)
        {
            return new SpeechModelStanding(model, SpeechModelState.Downloading, received);
        }

        return setback is null
            ? new SpeechModelStanding(model, SpeechModelState.Idle)
            : new SpeechModelStanding(model, SpeechModelState.Failed, null, setback);
    }
}
