using Carina.Domain.Segments;

namespace Carina.Infrastructure.Segments;

public sealed class SpeechModelBoard(SpeechModels models, SpeechModelFolder folder, ChosenAtOnce told) : ISpeechModelStandings
{
    private readonly Lock gate = new();

    private readonly List<SpeechModel> asked = [];

    private readonly HashSet<SpeechModelId> calledOff = [];

    private readonly Dictionary<SpeechModelId, SpeechModelPutOff> failures = [];

    private SpeechModel? chosen;

    private SpeechModel? wanted;

    private SpeechModelDownload? going;

    private long received;

    public SpeechModelInUse? InUse
    {
        get
        {
            lock (gate)
            {
                return InUseOf(Files());
            }
        }
    }

    public IReadOnlyList<SpeechModelStanding> Read()
    {
        lock (gate)
        {
            return Standings();
        }
    }

    public SpeechModelStanding Of(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        lock (gate)
        {
            return StandingOf(model);
        }
    }

    public SpeechModelStanding Of(SpeechModel model, SpeechModel chosenNow)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(chosenNow);

        lock (gate)
        {
            Follow(chosenNow);

            return StandingOf(model);
        }
    }

    public void LookAgain() => told.Tell();

    public void Choose(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        lock (gate)
        {
            Follow(model);
        }
    }

    public SpeechModelStanding Ask(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        lock (gate)
        {
            if (!IsGoing(model) && !asked.Contains(model) && folder.StandingOf(model) is not SpeechModelFiles.Checked)
            {
                Forget(model);
                asked.Add(model);
                told.Tell();
            }

            return StandingOf(model);
        }
    }

    public SpeechModelStanding CallOff(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        lock (gate)
        {
            if ((IsGoing(model) || IsInLine(model)) && folder.StandingOf(model) is not SpeechModelFiles.Checked)
            {
                StopGoing(model);
                Forget(model);
                calledOff.Add(model.Id);
            }

            return StandingOf(model);
        }
    }

    public SpeechModelRefusal? Delete(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        lock (gate)
        {
            if (WhyBusy(model) is { } refusal)
            {
                return refusal;
            }

            if (!folder.Delete(model))
            {
                return SpeechModelRefusal.NotDeleted;
            }

            StopGoing(model);
            Forget(model);

            return null;
        }
    }

    public void TakeStock(DateTimeOffset now)
    {
        lock (gate)
        {
            foreach (SpeechModel ready in models.Offered.Where(model => folder.StandingOf(model) is SpeechModelFiles.Checked))
            {
                Forget(ready);
            }

            wanted = chosen is { } model && IsWanted(model, now) ? model : null;
        }
    }

    public bool IsBeingDownloaded(SpeechModel model)
    {
        lock (gate)
        {
            return going?.Model == model;
        }
    }

    public SpeechModelDownload? Next()
    {
        lock (gate)
        {
            if (HeadOfTheLine(Files()) is not { } next)
            {
                return null;
            }

            LeaveTheLine(next);
            received = 0;
            going = new SpeechModelDownload(next);

            return going;
        }
    }

    public void Receive(SpeechModelDownload download, long bytes)
    {
        ArgumentNullException.ThrowIfNull(download);

        lock (gate)
        {
            if (going == download)
            {
                received = bytes;
            }
        }
    }

    public SpeechModelFetched? PutInPlace(SpeechModelDownload download, SpeechModelFile file)
    {
        ArgumentNullException.ThrowIfNull(download);

        lock (gate)
        {
            if (download.IsCalledOff)
            {
                return null;
            }

            SpeechModelFetched put = folder.Put(file);

            if (folder.StandingOf(download.Model) is SpeechModelFiles.Checked)
            {
                download.ComeIntoPlace();
            }

            return put;
        }
    }

    public bool End(SpeechModelDownload download, SpeechModelPutOff? putOff = null)
    {
        ArgumentNullException.ThrowIfNull(download);

        lock (gate)
        {
            going = null;

            if (download.IsCalledOff || putOff is null)
            {
                return false;
            }

            bool isNews = failures.GetValueOrDefault(download.Model.Id)?.Setback.Failure != putOff.Setback.Failure;

            failures[download.Model.Id] = putOff;

            return isNews;
        }
    }

    private void Follow(SpeechModel model)
    {
        chosen = model;
        wanted = wanted == model ? wanted : null;
    }

    private void StopGoing(SpeechModel model)
    {
        if (going is { } download && download.Model == model)
        {
            download.CallOff();
        }
    }

    private void Forget(SpeechModel model)
    {
        LeaveTheLine(model);
        calledOff.Remove(model.Id);
        failures.Remove(model.Id);
    }

    private void LeaveTheLine(SpeechModel model)
    {
        asked.Remove(model);
        wanted = wanted == model ? null : wanted;
    }

    private bool IsWanted(SpeechModel model, DateTimeOffset now)
        => folder.StandingOf(model) is SpeechModelFiles.Missing
           && !IsGoing(model)
           && !asked.Contains(model)
           && !calledOff.Contains(model.Id)
           && !(failures.GetValueOrDefault(model.Id)?.Until > now);

    private bool IsGoing(SpeechModel model) => going is { IsGoing: true } download && download.Model == model;

    private bool IsInLine(SpeechModel model) => wanted == model || asked.Contains(model);

    private SpeechModel? HeadOfTheLine(Dictionary<SpeechModelId, SpeechModelFiles> files)
        => asked.Append(wanted).FirstOrDefault(model => model is not null && files[model.Id] is SpeechModelFiles.Missing);

    private SpeechModelRefusal? WhyBusy(SpeechModel model) => StandingOf(model).State switch
    {
        SpeechModelState.Downloading => SpeechModelRefusal.Downloading,
        SpeechModelState.Waiting => SpeechModelRefusal.Waiting,
        SpeechModelState.Checking when IsInLine(model) => SpeechModelRefusal.Waiting,
        _ => null,
    };

    private SpeechModelStanding StandingOf(SpeechModel model) => Standings().Single(standing => standing.Model == model);

    private IReadOnlyList<SpeechModelStanding> Standings()
    {
        Dictionary<SpeechModelId, SpeechModelFiles> files = Files();
        SpeechModel? inUse = InUseOf(files)?.Model;
        SpeechModel? head = going is { IsGoing: true } download ? download.Model : HeadOfTheLine(files);

        return [.. models.Offered.Select(model => model == inUse ? new SpeechModelStanding(model, SpeechModelState.InUse) : NotInUse(model, files[model.Id], head))];
    }

    private SpeechModelStanding NotInUse(SpeechModel model, SpeechModelFiles files, SpeechModel? head) => files switch
    {
        SpeechModelFiles.Checked => new SpeechModelStanding(model, SpeechModelState.Ready),
        _ when model == head => new SpeechModelStanding(model, SpeechModelState.Downloading, IsGoing(model) ? received : 0),
        SpeechModelFiles.Unchecked => new SpeechModelStanding(model, SpeechModelState.Checking),
        _ when IsInLine(model) => new SpeechModelStanding(model, SpeechModelState.Waiting),
        _ when failures.GetValueOrDefault(model.Id) is { } putOff => new SpeechModelStanding(model, SpeechModelState.Failed, null, putOff.Setback),
        _ => new SpeechModelStanding(model, SpeechModelState.Missing),
    };

    private SpeechModelInUse? InUseOf(Dictionary<SpeechModelId, SpeechModelFiles> files)
        => chosen is null ? null : SpeechModelInUse.Of(chosen, models.Offered, files);

    private Dictionary<SpeechModelId, SpeechModelFiles> Files() => models.Offered.ToDictionary(model => model.Id, folder.StandingOf);
}
