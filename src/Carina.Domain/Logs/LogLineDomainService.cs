using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

namespace Carina.Domain.Logs;

public sealed class LogLineDomainService(
    ILogLineRepository lines,
    IEncodeJobRepository jobs,
    ILogSubjectLabelReader labels)
{
    public async Task<LogLinePage> ListAsync(LogLineAsk ask, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ask);

        LogLineSelection selection = await SelectionAsync(ask.Filter, cancellationToken);
        IReadOnlyList<LogLine> read = await lines.ListAsync(selection, ask.Before, ask.After, ask.Limit + 1, cancellationToken);
        bool more = read.Count > ask.Limit;
        IReadOnlyList<LogLine> page = !more ? read
            : ask.After is not null && ask.Before is null ? [.. read.Skip(1)]
            : [.. read.Take(ask.Limit)];

        return new LogLinePage(await LabelledAsync(page, cancellationToken), more);
    }

    public async Task<LogLineExport> ExportAsync(LogLineFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        LogLineSelection selection = await SelectionAsync(filter, cancellationToken);
        IReadOnlyList<LogLine> read = await lines.ListAsync(selection, null, null, LogLineExport.MostExported + 1, cancellationToken);

        if (read.Count <= LogLineExport.MostExported)
        {
            return new LogLineExport(read, 0);
        }

        long matching = await lines.CountAsync(selection, cancellationToken);

        return new LogLineExport([.. read.Take(LogLineExport.MostExported)], matching - LogLineExport.MostExported);
    }

    private async Task<LogLineSelection> SelectionAsync(LogLineFilter filter, CancellationToken cancellationToken)
        => new()
        {
            Source = filter.Source,
            Levels = filter.LevelsKept(),
            Text = string.IsNullOrEmpty(filter.Text) ? null : filter.Text,
            NamingAny = filter.Recording is { } recording ? await NamingAsync(recording, cancellationToken) : null,
        };

    private async Task<IReadOnlyList<LogSubject>> NamingAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        IReadOnlyList<EncodeJob> made = await jobs.ListForRecordingAsync(recording, cancellationToken);

        return
        [
            new LogSubject(LogSubjectKind.Recording, recording.Wire),
            .. made.Select(job => new LogSubject(LogSubjectKind.EncodeJob, job.Id.Wire)),
        ];
    }

    private async Task<IReadOnlyList<LabelledLogLine>> LabelledAsync(IReadOnlyList<LogLine> page, CancellationToken cancellationToken)
    {
        LogSubject[] named = [.. page.SelectMany(line => line.Subjects ?? []).Distinct()];
        LogSubjectLabels read = named.Length is 0
            ? LogSubjectLabels.None
            : await labels.ReadAsync(
                [.. IdsOf(named, LogSubjectKind.Recording).Select(id => new RecordingId(id))],
                [.. IdsOf(named, LogSubjectKind.EncodeJob).Select(id => new EncodeJobId(id))],
                [.. IdsOf(named, LogSubjectKind.Reservation).Select(id => new ReservationId(id))],
                cancellationToken);

        return [.. page.Select(line => new LabelledLogLine(line, [.. (line.Subjects ?? []).Select(subject => Labelled(subject, read))]))];
    }

    private static IEnumerable<Guid> IdsOf(IEnumerable<LogSubject> named, LogSubjectKind kind)
        => named
            .Where(subject => subject.Kind == kind)
            .Select(subject => GuidIn(subject.Id))
            .OfType<Guid>()
            .Distinct();

    private static LabelledLogSubject Labelled(LogSubject subject, LogSubjectLabels read)
        => (subject.Kind, GuidIn(subject.Id)) switch
        {
            (LogSubjectKind.Recording, { } id) => Recording(new RecordingId(id), read),
            (LogSubjectKind.EncodeJob, { } id) => EncodeJob(new EncodeJobId(id), read),
            (LogSubjectKind.Reservation, { } id) => Reservation(new ReservationId(id), read),
            _ => new LabelledLogSubject(subject.Kind, subject.Id, null, null),
        };

    private static LabelledLogSubject Recording(RecordingId id, LogSubjectLabels read)
        => new(LogSubjectKind.Recording, id.Wire, read.Recordings.GetValueOrDefault(id), null);

    private static LabelledLogSubject EncodeJob(EncodeJobId id, LogSubjectLabels read)
        => read.EncodeJobs.TryGetValue(id, out LogJobRecording? owner)
            ? new LabelledLogSubject(LogSubjectKind.EncodeJob, id.Value.ToString(), owner.Name, owner.Recording.Wire)
            : new LabelledLogSubject(LogSubjectKind.EncodeJob, id.Value.ToString(), null, null);

    private static LabelledLogSubject Reservation(ReservationId id, LogSubjectLabels read)
        => new(LogSubjectKind.Reservation, id.Value.ToString(), read.Reservations.GetValueOrDefault(id), null);

    private static Guid? GuidIn(string id)
        => Guid.TryParse(id, out Guid read) && read != Guid.Empty ? read : null;
}
